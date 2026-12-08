Imports System.Security.Cryptography
Imports MySql.Data.MySqlClient

''' <summary>How a session ended (sets user_sessions.end_reason and the login_history event).</summary>
Public Enum LogoutKind
    ''' <summary>The user clicked Log out.</summary>
    UserLogout
    ''' <summary>The window was closed while logged in.</summary>
    AppClosed
    ''' <summary>Inactivity timer (Phase 3).</summary>
    AutoLogout
    ''' <summary>The user backed out of the forced first-login password change.</summary>
    DeclinedPasswordChange
    ''' <summary>
    ''' An administrator ended the session, or changed the account (deactivated, suspended, deleted, new role,
    ''' password reset) while it was logged in. The session row was already closed by User Management.
    ''' </summary>
    EndedByAdmin
    ''' <summary>The administrator restored the database from a backup (Settings): everyone logs in again.</summary>
    AfterRestore
End Enum

''' <summary>
''' Log in / log out, sign up, first-login password change and the emailed-code password reset.
''' Rules come from studio_settings (max failed logins, OTP expiry, password policy). Every step that
''' changes a users row writes an audit_log row; every login attempt writes a login_history row.
''' Methods talk to MySQL: call them off the UI thread (Task.Run). Database errors are thrown as
''' MySqlException for the screen to show with Db.FriendlyMessage.
''' </summary>
Public NotInheritable Class AuthService

    Private Sub New()
    End Sub

    Private Const PasswordWorkFactor As Integer = 11
    Private Const CodeWorkFactor As Integer = 10
    ''' <summary>Wrong codes allowed per emailed code before a new one is needed.</summary>
    Public Const MaxCodeAttempts As Integer = 5
    ''' <summary>Seconds between two code requests.</summary>
    Public Const ResendCooldownSeconds As Integer = 60
    ''' <summary>Extra minutes after the code expires to finish typing the new password.</summary>
    Private Const ResetFinishGraceMinutes As Integer = 10

    Public Const InvalidCredentialsMessage As String = "Invalid username or password."

    ''' <summary>Hash compared against for unknown usernames, so they take as long as real ones.</summary>
    Private Shared ReadOnly TimingDummyHash As New Lazy(Of String)(
        Function() Global.BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), PasswordWorkFactor))

    ''' <summary>studio_settings, or the schema defaults if the row can't be read.</summary>
    Public Shared Function GetSettingsOrDefaults() As StudioSettings
        Try
            Return SettingsRepository.GetStudioSettings()
        Catch ex As Exception
            AppLog.Error("studio_settings could not be read; using defaults.", ex)
            Return StudioSettings.Defaults()
        End Try
    End Function

#Region "Log in / log out"

    Public Shared Function Login(username As String, password As String) As LoginResult
        username = If(username, "").Trim()
        Dim settings As StudioSettings = GetSettingsOrDefaults()
        Dim maxFailed As Integer = Math.Max(1, settings.MaxFailedLogins)

        Dim user As User = UserRepository.GetByUsername(username)
        If user Is Nothing Then
            VerifyPassword(password, TimingDummyHash.Value)
            SecurityRepository.AddLoginEvent(Nothing, username, SecurityRepository.LoginEvents.FailedLogin, details:="Unknown username")
            Return New LoginResult With {.Status = LoginStatus.InvalidCredentials, .AttemptsLeft = -1,
                                         .Message = InvalidCredentialsMessage}
        End If

        If user.IsLocked Then
            SecurityRepository.AddLoginEvent(user.Id, user.Username, SecurityRepository.LoginEvents.Blocked, details:="Account locked")
            Return New LoginResult With {.Status = LoginStatus.Locked, .Message = LockedMessage(maxFailed)}
        End If

        If Not VerifyPassword(password, user.PasswordHash) Then
            Dim r = UserRepository.RegisterFailedLogin(user.Id, maxFailed)
            SecurityRepository.AddLoginEvent(user.Id, user.Username, SecurityRepository.LoginEvents.FailedLogin,
                                             details:=$"Wrong password ({r.Failed} of {maxFailed})")
            If r.Locked Then
                If r.JustLocked Then OnAccountLocked(user, maxFailed)
                Return New LoginResult With {.Status = LoginStatus.Locked, .Message = LockedMessage(maxFailed)}
            End If
            Dim left As Integer = Math.Max(0, maxFailed - r.Failed)
            Dim msg As String = InvalidCredentialsMessage
            If left <= 2 Then msg &= $" {left} {If(left = 1, "try", "tries")} left before the account locks."
            Return New LoginResult With {.Status = LoginStatus.InvalidCredentials, .AttemptsLeft = left, .Message = msg}
        End If

        ' Right password. The account status decides whether they get in.
        Select Case user.Status
            Case UserStatuses.Active
                ' Handled below.
            Case UserStatuses.Pending
                Return Blocked(user, LoginStatus.Pending, "Pending approval",
                    "Your account is waiting for administrator approval. You can log in once it is approved.")
            Case UserStatuses.Suspended
                Return Blocked(user, LoginStatus.Suspended, "Account suspended",
                    "This account is suspended. Please contact the administrator.")
            Case Else
                Return Blocked(user, LoginStatus.Inactive, "Account inactive",
                    "This account is deactivated. Please contact the administrator.")
        End Select

        UserRepository.RegisterCorrectPassword(user.Id, stampLastLogin:=True)
        Dim sessionId As Integer = SecurityRepository.StartSession(user.Id)
        SecurityRepository.AddLoginEvent(user.Id, user.Username, SecurityRepository.LoginEvents.Login, sessionId,
                                         If(user.MustChangePassword, "Temporary password: must change it now", Nothing))
        user.FailedLoginAttempts = 0
        user.LastLoginAt = DateTime.Now
        Session.Start(user, sessionId)
        AppLog.Info($"{user.Username} logged in (session {sessionId}).")
        Return New LoginResult With {.Status = LoginStatus.Success, .User = user}
    End Function

    Private Shared Function Blocked(user As User, status As LoginStatus, detail As String, message As String) As LoginResult
        ' The password was right, so the wrong-password counter starts over.
        UserRepository.RegisterCorrectPassword(user.Id, stampLastLogin:=False)
        SecurityRepository.AddLoginEvent(user.Id, user.Username, SecurityRepository.LoginEvents.Blocked, details:=detail)
        Return New LoginResult With {.Status = status, .Message = message}
    End Function

    Private Shared Function LockedMessage(maxFailed As Integer) As String
        Return $"This account is locked after {maxFailed} failed log-in attempts. Ask the administrator to unlock it, " &
               "or use ""Forgot password?"" to reset your password by email."
    End Function

    Private Shared Sub OnAccountLocked(user As User, maxFailed As Integer)
        SecurityRepository.AddLoginEvent(user.Id, user.Username, SecurityRepository.LoginEvents.Locked,
                                         details:=$"Locked after {maxFailed} failed attempts")
        AuditService.Log(AuditService.Actions.Lock, "users", user.Id,
                         AuditService.Values("is_locked", False), AuditService.Values("is_locked", True),
                         $"Account {user.Username} locked after {maxFailed} failed log-in attempts",
                         actorName:="system")
        Try
            NotificationRepository.Add("System", "Account locked",
                                       $"{user.FullName} ({user.Username}) was locked after {maxFailed} failed log-in attempts.",
                                       "users", user.Id, UserRoles.Administrator,
                                       $"locked:{user.Id}:{DateTime.Now:yyyyMMddHHmmss}")
        Catch ex As Exception
            AppLog.Error("Could not add the account-locked notification.", ex)
        End Try
    End Sub

    ''' <summary>Ends the current session (if any) and records it. Never throws: logging out must always work.</summary>
    Public Shared Sub Logout(kind As LogoutKind)
        If Not Session.IsLoggedIn Then Return
        Dim user As User = Session.CurrentUser
        Dim sessionId As Integer = Session.SessionId
        Session.Clear()

        Dim endReason As String = SecurityRepository.SessionEndReasons.Logout
        Dim eventType As String = SecurityRepository.LoginEvents.Logout
        Dim details As String = Nothing
        Select Case kind
            Case LogoutKind.AppClosed
                endReason = SecurityRepository.SessionEndReasons.AppClosed
                details = "App closed"
            Case LogoutKind.AutoLogout
                endReason = SecurityRepository.SessionEndReasons.AutoLogout
                eventType = SecurityRepository.LoginEvents.AutoLogout
            Case LogoutKind.DeclinedPasswordChange
                details = "Left the first log-in password change"
            Case LogoutKind.AfterRestore
                details = "Logged out after restoring the database from a backup"
            Case LogoutKind.EndedByAdmin
                ' Usually already ended (with a "Session Ended" row) by User Management; a role change leaves it
                ' open, so close it here.
                endReason = SecurityRepository.SessionEndReasons.EndedByAdmin
                eventType = SecurityRepository.LoginEvents.SessionEnded
                details = "Logged out on this PC: the account was changed by an administrator"
        End Select

        Try
            Dim closedHere As Boolean = SecurityRepository.EndSession(sessionId, endReason)
            ' Ended by an administrator: their "Session Ended" row is already there.
            If closedHere OrElse kind <> LogoutKind.EndedByAdmin Then
                SecurityRepository.AddLoginEvent(user.Id, user.Username, eventType, sessionId, details)
            End If
            AppLog.Info($"{user.Username} logged out ({endReason}).")
        Catch ex As Exception
            AppLog.Error($"Could not record the logout of {user.Username}.", ex)
        End Try
    End Sub

#End Region

#Region "First-login password change"

    ''' <summary>
    ''' The logged-in user replaces a temporary password (must_change_password = 1). Their current
    ''' password was just checked at login, so it isn't asked again.
    ''' </summary>
    Public Shared Function ChangeTemporaryPassword(newPassword As String) As ActionResult
        If Not Session.IsLoggedIn Then Return ActionResult.Fail("You are no longer logged in. Log in again.")
        Dim current As User = UserRepository.GetById(Session.CurrentUser.Id)
        If current Is Nothing Then Return ActionResult.Fail("This account no longer exists.")

        Dim policy As PasswordPolicy = GetSettingsOrDefaults().GetPasswordPolicy()
        Dim problem As String = policy.Problem(newPassword, current.Username)
        If problem IsNot Nothing Then Return ActionResult.Fail(problem)
        If VerifyPassword(newPassword, current.PasswordHash) Then
            Return ActionResult.Fail("Choose a password different from the temporary one.")
        End If

        UserRepository.UpdatePassword(current.Id, HashPassword(newPassword), unlock:=False)
        Session.CurrentUser.MustChangePassword = False
        AuditService.Log(AuditService.Actions.ChangePassword, "users", current.Id,
                         AuditService.Values("must_change_password", True),
                         AuditService.Values("must_change_password", False),
                         "Replaced the temporary password at first log-in")
        Return ActionResult.Success()
    End Function

#End Region

#Region "Sign up"

    ''' <summary>Creates a Staff account with status Pending (an administrator approves it later).</summary>
    Public Shared Function SignUp(fullName As String, username As String, email As String,
                                  password As String, acceptedTerms As Boolean) As ActionResult
        fullName = If(fullName, "").Trim()
        username = If(username, "").Trim()
        email = If(email, "").Trim()

        If fullName.Length < 2 Then Return ActionResult.Fail("Enter your full name.")
        If fullName.Length > 120 Then Return ActionResult.Fail("The full name is too long (120 characters at most).")
        If Not Validators.IsValidUsername(username) Then
            Return ActionResult.Fail("Usernames are 3-50 characters: letters, numbers, dot, underscore or hyphen.")
        End If
        If Not Validators.IsValidEmail(email) Then Return ActionResult.Fail("Enter a valid email address.")
        Dim problem As String = GetSettingsOrDefaults().GetPasswordPolicy().Problem(password, username)
        If problem IsNot Nothing Then Return ActionResult.Fail(problem)
        If Not acceptedTerms Then Return ActionResult.Fail("Please agree to the Terms and Privacy Policy.")

        If UserRepository.UsernameExists(username) Then Return ActionResult.Fail("That username is already taken. Try another one.")
        If UserRepository.EmailExists(email) Then Return ActionResult.Fail("An account with this email already exists.")

        Dim newId As Integer
        Try
            newId = UserRepository.InsertSignUp(fullName, username, email, HashPassword(password))
        Catch ex As MySqlException When ex.Number = 1062
            ' Someone took the name or email between the check and the insert.
            Return ActionResult.Fail("That username or email is already in use.")
        End Try

        AuditService.Log(AuditService.Actions.SignUp, "users", newId, Nothing,
                         AuditService.Values("full_name", fullName, "username", username, "email", email,
                                             "role", UserRoles.Staff, "status", UserStatuses.Pending),
                         "Self sign-up, waiting for approval", actorId:=newId, actorName:=username)
        Try
            NotificationRepository.Add("System", "New account waiting for approval",
                                       $"{fullName} ({username}) signed up and needs an administrator's approval.",
                                       "users", newId, UserRoles.Administrator, $"signup:{newId}")
        Catch ex As Exception
            AppLog.Error("Could not add the sign-up notification.", ex)
        End Try
        Return ActionResult.Success()
    End Function

#End Region

#Region "Forgot password (emailed 6-digit code)"

    ''' <summary>Step 1: finds the account by username or email.</summary>
    Public Shared Function FindAccountForReset(usernameOrEmail As String) As ResetAccountResult
        Dim text As String = If(usernameOrEmail, "").Trim()
        If text.Length = 0 Then Return New ResetAccountResult With {.Message = "Enter your username or email address."}

        Dim user As User = UserRepository.FindByUsernameOrEmail(text)
        If user Is Nothing Then
            Return New ResetAccountResult With {.Message = "No account matches that username or email address."}
        End If
        Select Case user.Status
            Case UserStatuses.Pending
                Return New ResetAccountResult With {.Message = "This account is still waiting for administrator approval."}
            Case UserStatuses.Inactive, UserStatuses.Suspended
                Return New ResetAccountResult With {.Message = "This account is not active. Please contact the administrator."}
        End Select
        Return New ResetAccountResult With {.Ok = True, .UserId = user.Id, .Username = user.Username,
                                            .MaskedEmail = Validators.MaskEmail(user.Email)}
    End Function

    ''' <summary>Sends (or re-sends) a new code. A new code makes earlier ones stop working.</summary>
    Public Shared Function SendResetCode(userId As Integer) As SendCodeResult
        Dim user As User = UserRepository.GetById(userId)
        If user Is Nothing Then Return New SendCodeResult With {.Message = "This account no longer exists."}
        Dim settings As StudioSettings = GetSettingsOrDefaults()

        Dim latest As PasswordResetRow = SecurityRepository.GetLatestReset(userId)
        If latest IsNot Nothing AndAlso Not latest.UsedAt.HasValue Then
            Dim waited As Integer = CInt(Math.Floor((latest.DbNow - latest.RequestedAt).TotalSeconds))
            If waited < ResendCooldownSeconds Then
                Dim wait As Integer = ResendCooldownSeconds - waited
                Return New SendCodeResult With {.RetryAfterSeconds = wait,
                    .Message = $"A code was just sent. You can ask for a new one in {wait} seconds."}
            End If
        End If

        Dim code As String = NewResetCode()
        Dim minutes As Integer = Math.Max(1, settings.OtpExpiryMinutes)

        If EmailService.IsDevMode Then
            Dim row = SecurityRepository.InsertReset(userId, HashCode(code), user.Email, minutes)
            AppLog.Warn($"DEV MODE (email not configured): password reset code for '{user.Username}' is {code}, " &
                        $"expires {row.ExpiresAt:yyyy-MM-dd HH:mm:ss}.")
            Return New SendCodeResult With {.Ok = True, .ExpiresAt = row.ExpiresAt, .ExpiresInSeconds = minutes * 60,
                                            .DevMode = True, .DevCode = code}
        End If

        ' Email first, then store it: a failed send must not leave a code that blocks Resend for a minute.
        Dim sent As ActionResult = EmailService.SendResetCode(user.Email, user.FullName, code, minutes, settings.StudioName)
        If Not sent.Ok Then Return New SendCodeResult With {.Message = sent.Message}
        Dim stored = SecurityRepository.InsertReset(userId, HashCode(code), user.Email, minutes)
        Return New SendCodeResult With {.Ok = True, .ExpiresAt = stored.ExpiresAt, .ExpiresInSeconds = minutes * 60}
    End Function

    ''' <summary>Step 2: checks the code against the newest request (expiry, attempts, single use).</summary>
    Public Shared Function VerifyResetCode(userId As Integer, code As String) As VerifyCodeResult
        code = If(code, "").Trim()
        Dim latest As PasswordResetRow = SecurityRepository.GetLatestReset(userId)
        If latest Is Nothing OrElse latest.UsedAt.HasValue Then
            Return New VerifyCodeResult With {.Message = "There is no active code. Click ""Resend code"" to get one."}
        End If
        If latest.DbNow > latest.ExpiresAt Then
            Return New VerifyCodeResult With {.Message = "This code has expired. Click ""Resend code"" to get a new one."}
        End If
        If latest.Attempts >= MaxCodeAttempts Then
            Return New VerifyCodeResult With {.Message = "Too many wrong codes. Click ""Resend code"" to get a new one."}
        End If
        If code.Length <> 6 OrElse Not code.All(AddressOf Char.IsDigit) OrElse
           Not Global.BCrypt.Net.BCrypt.Verify(code, latest.OtpHash) Then
            SecurityRepository.AddResetAttempt(latest.Id)
            Dim left As Integer = MaxCodeAttempts - (latest.Attempts + 1)
            Return New VerifyCodeResult With {.Message = If(left > 0,
                $"That code is not right. {left} {If(left = 1, "try", "tries")} left.",
                "That code is not right. Click ""Resend code"" to get a new one.")}
        End If
        SecurityRepository.MarkResetVerified(latest.Id)
        Return New VerifyCodeResult With {.Ok = True, .ResetId = latest.Id}
    End Function

    ''' <summary>
    ''' Step 3: saves the new password. Also unlocks the account (the code proves the user owns it) and
    ''' marks the code used so it can't be used again.
    ''' </summary>
    Public Shared Function CompleteReset(userId As Integer, resetId As Integer, newPassword As String) As ActionResult
        Dim latest As PasswordResetRow = SecurityRepository.GetLatestReset(userId)
        If latest Is Nothing OrElse latest.Id <> resetId OrElse Not latest.VerifiedAt.HasValue OrElse latest.UsedAt.HasValue OrElse
           latest.DbNow > latest.ExpiresAt.AddMinutes(ResetFinishGraceMinutes) Then
            Return ActionResult.Fail("This reset is no longer valid. Go back and request a new code.")
        End If
        Dim user As User = UserRepository.GetById(userId)
        If user Is Nothing Then Return ActionResult.Fail("This account no longer exists.")

        Dim problem As String = GetSettingsOrDefaults().GetPasswordPolicy().Problem(newPassword, user.Username)
        If problem IsNot Nothing Then Return ActionResult.Fail(problem)

        UserRepository.UpdatePassword(userId, HashPassword(newPassword), unlock:=True)
        SecurityRepository.MarkResetUsed(resetId)
        AuditService.Log(AuditService.Actions.ResetPassword, "users", userId,
                         AuditService.Values("is_locked", user.IsLocked, "failed_login_attempts", user.FailedLoginAttempts,
                                             "must_change_password", user.MustChangePassword),
                         AuditService.Values("is_locked", False, "failed_login_attempts", 0, "must_change_password", False),
                         If(EmailService.IsDevMode, "Password reset with a DEV MODE code (email not configured)",
                                                    "Password reset with an emailed code"),
                         actorId:=user.Id, actorName:=user.Username)
        Return ActionResult.Success()
    End Function

#End Region

#Region "Hashing"

    Friend Shared Function HashPassword(password As String) As String
        Return Global.BCrypt.Net.BCrypt.HashPassword(password, PasswordWorkFactor)
    End Function

    Private Shared Function HashCode(code As String) As String
        Return Global.BCrypt.Net.BCrypt.HashPassword(code, CodeWorkFactor)
    End Function

    Friend Shared Function VerifyPassword(password As String, hash As String) As Boolean
        If String.IsNullOrEmpty(password) OrElse String.IsNullOrEmpty(hash) Then Return False
        Try
            Return Global.BCrypt.Net.BCrypt.Verify(password, hash)
        Catch ex As Global.BCrypt.Net.SaltParseException
            AppLog.Error("A stored password hash is malformed.", ex)
            Return False
        End Try
    End Function

    ''' <summary>Uniform random 6-digit code from a cryptographic random generator.</summary>
    Private Shared Function NewResetCode() As String
        Dim bytes(3) As Byte
        Dim value As UInteger
        Const limit As UInteger = 4294000000UI   ' largest multiple of 1,000,000 below 2^32: no bias
        Using rng = RandomNumberGenerator.Create()
            Do
                rng.GetBytes(bytes)
                value = BitConverter.ToUInt32(bytes, 0)
            Loop While value >= limit
        End Using
        Return (value Mod 1000000UI).ToString("000000")
    End Function

#End Region

End Class
