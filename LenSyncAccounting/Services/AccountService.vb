Imports MySql.Data.MySqlClient

''' <summary>
''' My Account (Phase 8): the logged-in user (Staff, or an administrator from Settings) edits their own profile and
''' changes their own password. Only ever touches Session.CurrentUser's row. The password change needs the current
''' password and follows the same rules as sign-up (studio_settings password policy); BCrypt hashes only.
''' Every change writes an audit_log row (table "users"; never a password or hash).
''' Methods talk to MySQL: call them off the UI thread.
''' </summary>
Public NotInheritable Class AccountService

    Private Sub New()
    End Sub

    ''' <summary>The logged-in user's own account.</summary>
    Public Shared Function GetMyAccount() As UserRow
        RequireLoggedIn()
        Dim u As UserRow = UserManagementRepository.ReadOwnAccount(Session.CurrentUser.Id)
        If u Is Nothing OrElse u.IsDeleted Then Throw New UserActionException("This account no longer exists.")
        Return u
    End Function

    ''' <summary>Saves the user's own full name, email and contact number (username and role are the administrator's).</summary>
    Public Shared Function UpdateMyProfile(fullName As String, email As String, contactNo As String) As ActionResult
        RequireLoggedIn()
        Dim me_ As UserRow = GetMyAccount()
        Dim input As New UserInput With {.FullName = fullName, .Username = me_.Username, .Email = email, .ContactNo = contactNo,
                                         .Role = me_.Role, .Status = me_.Status}
        Dim u As UserInput
        Try
            u = UserManagementRepository.Normalize(input)
        Catch ex As UserActionException
            Return ActionResult.Fail(ex.Message)
        End Try

        Dim oldV As New Dictionary(Of String, Object)
        Dim newV As New Dictionary(Of String, Object)
        For Each f In {Tuple.Create("full_name", me_.FullName, u.FullName), Tuple.Create("email", me_.Email, u.Email),
                       Tuple.Create("contact_no", me_.ContactNo, u.ContactNo)}
            If Not String.Equals(If(f.Item2, ""), f.Item3, StringComparison.Ordinal) Then
                oldV(f.Item1) = If(String.IsNullOrEmpty(f.Item2), Nothing, f.Item2)
                newV(f.Item1) = If(f.Item3.Length = 0, Nothing, f.Item3)
            End If
        Next
        If newV.Count = 0 Then Return ActionResult.Success("Nothing changed.")

        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    Using cmd As New MySqlCommand("SELECT COUNT(*) FROM users WHERE email = @e AND id <> @id", conn, tx)
                        cmd.Parameters.AddWithValue("@e", u.Email)
                        cmd.Parameters.AddWithValue("@id", me_.Id)
                        If Convert.ToInt32(cmd.ExecuteScalar()) > 0 Then Return ActionResult.Fail("Another account already uses this email address.")
                    End Using
                    Using cmd As New MySqlCommand(
                        "UPDATE users SET full_name = @name, email = @e, contact_no = @c WHERE id = @id AND is_deleted = 0", conn, tx)
                        cmd.Parameters.AddWithValue("@name", u.FullName)
                        cmd.Parameters.AddWithValue("@e", u.Email)
                        cmd.Parameters.AddWithValue("@c", If(u.ContactNo.Length = 0, DBNull.Value, CObj(u.ContactNo)))
                        cmd.Parameters.AddWithValue("@id", me_.Id)
                        cmd.ExecuteNonQuery()
                    End Using
                    AuditService.Log(conn, tx, AuditService.Actions.Edit, UserRules.Table, me_.Id, oldV, newV,
                                     $"{me_.Username} updated their own profile in My Account: {String.Join(", ", newV.Keys)}")
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1062
            Return ActionResult.Fail("Another account already uses this email address.")
        End Try

        Dim cu As User = Session.CurrentUser
        If cu IsNot Nothing Then
            cu.FullName = u.FullName
            cu.Email = u.Email
            cu.ContactNo = If(u.ContactNo.Length = 0, Nothing, u.ContactNo)
        End If
        Return ActionResult.Success("Your profile was saved.")
    End Function

    ''' <summary>
    ''' Changes the user's own password: the current one must be right, the new one must meet the password rules,
    ''' differ from the current one and match the confirmation.
    ''' </summary>
    Public Shared Function ChangeMyPassword(currentPassword As String, newPassword As String, confirmPassword As String) As ActionResult
        RequireLoggedIn()
        Dim user As User = UserRepository.GetById(Session.CurrentUser.Id)
        If user Is Nothing Then Return ActionResult.Fail("This account no longer exists.")
        If String.IsNullOrEmpty(currentPassword) Then Return ActionResult.Fail("Enter your current password.")
        If Not AuthService.VerifyPassword(currentPassword, user.PasswordHash) Then
            AppLog.Warn($"{user.Username} typed a wrong current password in My Account.")
            Return ActionResult.Fail("Your current password is not right.")
        End If
        Dim problem As String = AuthService.GetSettingsOrDefaults().GetPasswordPolicy().Problem(newPassword, user.Username)
        If problem IsNot Nothing Then Return ActionResult.Fail(problem)
        If newPassword <> If(confirmPassword, "") Then Return ActionResult.Fail("The two new passwords do not match.")
        If AuthService.VerifyPassword(newPassword, user.PasswordHash) Then
            Return ActionResult.Fail("Choose a password different from your current one.")
        End If

        UserRepository.UpdatePassword(user.Id, AuthService.HashPassword(newPassword), unlock:=False)
        If Session.CurrentUser IsNot Nothing Then Session.CurrentUser.MustChangePassword = False
        AuditService.Log(AuditService.Actions.ChangePassword, UserRules.Table, user.Id,
                         AuditService.Values("must_change_password", user.MustChangePassword),
                         AuditService.Values("must_change_password", False),
                         $"{user.Username} changed their own password in My Account")
        Return ActionResult.Success("Your password was changed. Use the new one next time you log in.")
    End Function

    Private Shared Sub RequireLoggedIn()
        If Not Session.IsLoggedIn Then Throw New UserActionException("You are not logged in.")
    End Sub

End Class
