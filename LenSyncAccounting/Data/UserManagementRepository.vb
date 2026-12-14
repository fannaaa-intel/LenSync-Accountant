Imports MySql.Data.MySqlClient

''' <summary>
''' User Management (Phase 8, administrator only): the users list, Add / Edit, Approve / Activate / Deactivate /
''' Suspend, Unlock, Reset password, soft Delete, ended sessions, login history, reset-code requests and the
''' activity log (audit_log). Every method checks Session.IsAdmin, and every change also re-reads the acting
''' account in the database (a demoted admin's old window can't keep working). Changes run in one transaction
''' with their audit_log row (table "users", old → new values, never password hashes).
''' Rules: users are never hard-deleted; an administrator can't deactivate, suspend, demote or delete their own
''' account; nothing may leave the studio without an active administrator (the trg_users_bu trigger enforces
''' the same). Deactivate / Suspend / Delete / Reset password end the user's open sessions.
''' Methods talk to MySQL: call them off the UI thread.
''' </summary>
Public NotInheritable Class UserManagementRepository

    Private Sub New()
    End Sub

    Private Const UserSelect As String =
        "SELECT u.id, u.full_name, u.username, u.email, COALESCE(u.contact_no, '') AS contact_no, u.role, u.status, " &
        "       u.is_locked, u.locked_at, u.failed_login_attempts, u.last_login_at, u.must_change_password, u.password_changed_at, " &
        "       u.created_at, COALESCE(c.username, '') AS created_by_name, u.approved_at, COALESCE(a.username, '') AS approved_by_name, " &
        "       u.is_deleted, u.deleted_at, COALESCE(d.username, '') AS deleted_by_name, " &
        "       (SELECT COUNT(*) FROM user_sessions s WHERE s.user_id = u.id AND s.ended_at IS NULL) AS active_sessions " &
        "FROM users u " &
        "LEFT JOIN users c ON c.id = u.created_by " &
        "LEFT JOIN users a ON a.id = u.approved_by " &
        "LEFT JOIN users d ON d.id = u.deleted_by "

    Private Const SessionSelect As String =
        "SELECT s.id, s.user_id, u.username, u.full_name, u.role, COALESCE(s.machine_name, '') AS machine_name, " &
        "       s.started_at, s.last_activity_at, s.ended_at, COALESCE(s.end_reason, '') AS end_reason " &
        "FROM user_sessions s JOIN users u ON u.id = s.user_id "

#Region "Reading"

    ''' <summary>Every account (deleted ones too, for the Deleted filter) and the open sessions.</summary>
    Public Shared Function LoadPage() As UserPageData
        RequireAdmin("open User Management")
        Dim data As New UserPageData()
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(UserSelect &
                "ORDER BY u.is_deleted, FIELD(u.status, 'Pending', 'Active', 'Suspended', 'Inactive'), u.full_name, u.id", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        data.Users.Add(MapUser(r))
                    End While
                End Using
            End Using
            data.ActiveSessions = ReadSessions(conn, "WHERE s.ended_at IS NULL ORDER BY s.started_at DESC")
        End Using
        Return data
    End Function

    ''' <summary>One account (Nothing when there is no such id).</summary>
    Public Shared Function GetUser(id As Integer) As UserRow
        RequireAdmin("view users")
        Using conn = Db.GetConnection()
            Return ReadUser(conn, Nothing, id)
        End Using
    End Function

    ''' <summary>The logged-in user's own row (My Account). No admin check: it only ever reads the caller's own id.</summary>
    Friend Shared Function ReadOwnAccount(id As Integer) As UserRow
        Using conn = Db.GetConnection()
            Return ReadUser(conn, Nothing, id)
        End Using
    End Function

    ''' <summary>Sessions still open (ended_at IS NULL), newest first.</summary>
    Public Shared Function GetActiveSessions() As List(Of SessionRow)
        RequireAdmin("view sessions")
        Using conn = Db.GetConnection()
            Return ReadSessions(conn, "WHERE s.ended_at IS NULL ORDER BY s.started_at DESC")
        End Using
    End Function

    ''' <summary>login_history in a date range, newest first; search matches the username, machine or details.</summary>
    Public Shared Function GetLoginHistory(filter As LoginHistoryFilter) As List(Of LoginEventRow)
        RequireAdmin("view the login history")
        Dim sql As String =
            "SELECT id, occurred_at, user_id, username, event_type, COALESCE(machine_name, '') AS machine_name, COALESCE(details, '') AS details " &
            "FROM login_history WHERE occurred_at >= @from AND occurred_at < @to " &
            "  AND (@ev = '' OR event_type = @ev) " &
            "  AND (@q = '' OR username LIKE @like OR machine_name LIKE @like OR details LIKE @like) " &
            "ORDER BY occurred_at DESC, id DESC LIMIT @lim"
        Dim list As New List(Of LoginEventRow)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@from", filter.FromDate)
                cmd.Parameters.AddWithValue("@to", filter.ToExclusive)
                cmd.Parameters.AddWithValue("@ev", If(filter.EventType, ""))
                Dim q As String = If(filter.Search, "").Trim()
                cmd.Parameters.AddWithValue("@q", q)
                cmd.Parameters.AddWithValue("@like", LikePattern(q))
                cmd.Parameters.AddWithValue("@lim", Math.Max(1, filter.Limit))
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(New LoginEventRow With {
                            .Id = Convert.ToInt64(r("id")),
                            .OccurredAt = r.GetDateTime("occurred_at"),
                            .UserId = If(r.IsDBNull(r.GetOrdinal("user_id")), CType(Nothing, Integer?), r.GetInt32("user_id")),
                            .Username = r.GetString("username"),
                            .EventType = r.GetString("event_type"),
                            .MachineName = r.GetString("machine_name"),
                            .Details = r.GetString("details")})
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Emailed reset-code requests (password_resets), newest first. The codes themselves are never read.</summary>
    Public Shared Function GetPasswordResets(Optional limit As Integer = 500) As List(Of PasswordResetInfo)
        RequireAdmin("view password reset requests")
        Const sql As String =
            "SELECT p.id, u.username, p.sent_to_email, p.requested_at, p.expires_at, p.verified_at, p.used_at, p.attempts, NOW() AS db_now " &
            "FROM password_resets p JOIN users u ON u.id = p.user_id ORDER BY p.requested_at DESC, p.id DESC LIMIT @lim"
        Dim list As New List(Of PasswordResetInfo)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@lim", Math.Max(1, limit))
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(New PasswordResetInfo With {
                            .Id = r.GetInt32("id"),
                            .Username = r.GetString("username"),
                            .SentTo = Validators.MaskEmail(r.GetString("sent_to_email")),
                            .RequestedAt = r.GetDateTime("requested_at"),
                            .ExpiresAt = r.GetDateTime("expires_at"),
                            .VerifiedAt = NullableDate(r, "verified_at"),
                            .UsedAt = NullableDate(r, "used_at"),
                            .Attempts = r.GetInt32("attempts"),
                            .DbNow = r.GetDateTime("db_now")})
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    ''' <summary>The activity log (audit_log), newest first: by user, type (Add / Edit / Delete / Other), action, date range and free text.</summary>
    Public Shared Function SearchAudit(filter As AuditFilter) As AuditSearchResult
        RequireAdmin("view the activity log")
        Dim grouped As New List(Of String)
        If Not String.IsNullOrEmpty(filter.Group) AndAlso filter.Group <> AuditGroups.All Then grouped = AuditGroups.ActionsFor(filter.Group)
        Dim groupSql As String = If(grouped.Count = 0, "", "  AND action " & If(filter.Group = AuditGroups.Other, "NOT IN (", "IN (") &
                                    String.Join(", ", grouped.Select(Function(a, i) "@g" & i)) & ") ")
        Dim sql As String =
            "SELECT id, created_at, user_id, COALESCE(username, '') AS username, action, COALESCE(table_name, '') AS table_name, " &
            "       record_id, COALESCE(description, '') AS description, COALESCE(old_values, '') AS old_values, " &
            "       COALESCE(new_values, '') AS new_values, COALESCE(machine_name, '') AS machine_name " &
            "FROM audit_log WHERE created_at >= @from AND created_at < @to " &
            "  AND (@u = '' OR username = @u) AND (@a = '' OR action = @a) " & groupSql &
            "  AND (@q = '' OR description LIKE @like OR table_name LIKE @like OR CAST(record_id AS CHAR) = @q) " &
            "ORDER BY created_at DESC, id DESC LIMIT @lim"
        Dim result As New AuditSearchResult()
        Dim limit As Integer = Math.Max(1, filter.Limit)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@from", filter.FromDate)
                cmd.Parameters.AddWithValue("@to", filter.ToExclusive)
                cmd.Parameters.AddWithValue("@u", If(filter.Username, ""))
                cmd.Parameters.AddWithValue("@a", If(filter.Action, ""))
                For i As Integer = 0 To grouped.Count - 1
                    cmd.Parameters.AddWithValue("@g" & i, grouped(i))
                Next
                Dim q As String = If(filter.Search, "").Trim()
                cmd.Parameters.AddWithValue("@q", q)
                cmd.Parameters.AddWithValue("@like", LikePattern(q))
                cmd.Parameters.AddWithValue("@lim", limit + 1)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        result.Rows.Add(New AuditLogRow With {
                            .Id = Convert.ToInt64(r("id")),
                            .CreatedAt = r.GetDateTime("created_at"),
                            .UserId = If(r.IsDBNull(r.GetOrdinal("user_id")), CType(Nothing, Integer?), r.GetInt32("user_id")),
                            .Username = r.GetString("username"),
                            .Action = r.GetString("action"),
                            .TableName = r.GetString("table_name"),
                            .RecordId = If(r.IsDBNull(r.GetOrdinal("record_id")), CType(Nothing, Long?), Convert.ToInt64(r("record_id"))),
                            .Description = r.GetString("description"),
                            .OldValues = r.GetString("old_values"),
                            .NewValues = r.GetString("new_values"),
                            .MachineName = r.GetString("machine_name")})
                    End While
                End Using
            End Using
        End Using
        If result.Rows.Count > limit Then
            result.Rows.RemoveAt(result.Rows.Count - 1)
            result.Truncated = True
        End If
        Return result
    End Function

    ''' <summary>The users and actions that appear in the activity log (for its filters).</summary>
    Public Shared Function GetAuditOptions() As Tuple(Of List(Of String), List(Of String))
        RequireAdmin("view the activity log")
        Dim users As New List(Of String)
        Dim actions As New List(Of String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT DISTINCT username FROM audit_log WHERE username IS NOT NULL AND username <> '' ORDER BY username", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        users.Add(r.GetString(0))
                    End While
                End Using
            End Using
            Using cmd As New MySqlCommand("SELECT DISTINCT action FROM audit_log ORDER BY action", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        actions.Add(r.GetString(0))
                    End While
                End Using
            End Using
        End Using
        Return Tuple.Create(users, actions)
    End Function

#End Region

#Region "Add / Edit"

    ''' <summary>
    ''' Adds an account with a temporary password (must_change_password = 1: the user sets their own at the first
    ''' log-in). Status Active (approved now), Pending or Inactive. Returns the new id.
    ''' </summary>
    Public Shared Function AddUser(input As UserInput, temporaryPassword As String) As Integer
        RequireAdmin("add users")
        Dim u As UserInput = Normalize(input)
        If u.Status = UserStatuses.Suspended Then Throw New UserActionException("A new account can be Active, Pending or Inactive.")
        Dim problem As String = AuthService.GetSettingsOrDefaults().GetPasswordPolicy().Problem(temporaryPassword, u.Username)
        If problem IsNot Nothing Then Throw New UserActionException("Temporary password: " & problem)
        Dim hash As String = AuthService.HashPassword(temporaryPassword)
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    RequireAdminInDb(conn, tx)
                    CheckUnique(conn, tx, u, 0)
                    Dim newId As Integer
                    Using cmd As New MySqlCommand(
                        "INSERT INTO users (full_name, username, email, contact_no, password_hash, role, status, must_change_password, " &
                        "                   created_by, approved_by, approved_at) " &
                        "VALUES (@name, @u, @e, @c, @h, @role, @status, 1, @me, @appr, IF(@appr IS NULL, NULL, NOW()))", conn, tx)
                        cmd.Parameters.AddWithValue("@name", u.FullName)
                        cmd.Parameters.AddWithValue("@u", u.Username)
                        cmd.Parameters.AddWithValue("@e", u.Email)
                        cmd.Parameters.AddWithValue("@c", If(u.ContactNo.Length = 0, DBNull.Value, CObj(u.ContactNo)))
                        cmd.Parameters.AddWithValue("@h", hash)
                        cmd.Parameters.AddWithValue("@role", u.Role)
                        cmd.Parameters.AddWithValue("@status", u.Status)
                        cmd.Parameters.AddWithValue("@me", Me_())
                        cmd.Parameters.AddWithValue("@appr", If(u.Status = UserStatuses.Active, CObj(Me_()), DBNull.Value))
                        cmd.ExecuteNonQuery()
                        newId = CInt(cmd.LastInsertedId)
                    End Using
                    AuditService.Log(conn, tx, AuditService.Actions.Add, UserRules.Table, newId, Nothing,
                                     AuditService.Values("full_name", u.FullName, "username", u.Username, "email", u.Email,
                                                         "contact_no", NullIfEmpty(u.ContactNo), "role", u.Role, "status", u.Status,
                                                         "must_change_password", True),
                                     $"Added user {u.Username} ({u.Role}, {u.Status}) with a temporary password")
                    tx.Commit()
                    Return newId
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1062
            Throw New UserActionException("That username or email is already in use.")
        Catch ex As MySqlException When ex.Number = 1644
            Throw New UserActionException(ex.Message)
        End Try
    End Function

    ''' <summary>
    ''' Saves name, username, email, contact, role and status. Returns False when nothing changed (no audit row).
    ''' Status may move to Active (approves a Pending sign-up), Inactive or Suspended; never back to Pending.
    ''' </summary>
    Public Shared Function UpdateUser(id As Integer, input As UserInput) As Boolean
        RequireAdmin("edit users")
        Dim u As UserInput = Normalize(input)
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    RequireAdminInDb(conn, tx)
                    Dim old As UserRow = LockUser(conn, tx, id)
                    If u.Status = UserStatuses.Pending AndAlso old.Status <> UserStatuses.Pending Then
                        Throw New UserActionException("Pending is only for new sign-ups waiting for approval. Choose Active, Inactive or Suspended.")
                    End If
                    Dim leavesAdmin As Boolean = old.IsAdmin AndAlso old.Status = UserStatuses.Active AndAlso
                                                 (u.Role <> UserRoles.Administrator OrElse u.Status <> UserStatuses.Active)
                    If id = Me_() Then
                        If old.Role <> u.Role Then Throw New UserActionException("You can't change your own role. Another administrator has to do it.")
                        If old.Status <> u.Status Then Throw New UserActionException("You can't change the status of your own account.")
                    End If
                    If leavesAdmin Then RequireAnotherAdmin(conn, tx, id, "change")
                    CheckUnique(conn, tx, u, id)

                    Dim oldV As New Dictionary(Of String, Object)
                    Dim newV As New Dictionary(Of String, Object)
                    AddIfChanged(oldV, newV, "full_name", old.FullName, u.FullName)
                    AddIfChanged(oldV, newV, "username", old.Username, u.Username)
                    AddIfChanged(oldV, newV, "email", old.Email, u.Email)
                    AddIfChanged(oldV, newV, "contact_no", old.ContactNo, u.ContactNo)
                    AddIfChanged(oldV, newV, "role", old.Role, u.Role)
                    AddIfChanged(oldV, newV, "status", old.Status, u.Status)
                    If newV.Count = 0 Then Return False

                    Dim approve As Boolean = old.Status = UserStatuses.Pending AndAlso u.Status = UserStatuses.Active
                    Using cmd As New MySqlCommand(
                        "UPDATE users SET full_name = @name, username = @u, email = @e, contact_no = @c, role = @role, status = @status, " &
                        "  approved_by = IF(@approve = 1, @me, approved_by), approved_at = IF(@approve = 1, NOW(), approved_at) " &
                        "WHERE id = @id", conn, tx)
                        cmd.Parameters.AddWithValue("@name", u.FullName)
                        cmd.Parameters.AddWithValue("@u", u.Username)
                        cmd.Parameters.AddWithValue("@e", u.Email)
                        cmd.Parameters.AddWithValue("@c", If(u.ContactNo.Length = 0, DBNull.Value, CObj(u.ContactNo)))
                        cmd.Parameters.AddWithValue("@role", u.Role)
                        cmd.Parameters.AddWithValue("@status", u.Status)
                        cmd.Parameters.AddWithValue("@approve", If(approve, 1, 0))
                        cmd.Parameters.AddWithValue("@me", Me_())
                        cmd.Parameters.AddWithValue("@id", id)
                        cmd.ExecuteNonQuery()
                    End Using
                    Dim ended As Integer = 0
                    If old.Status = UserStatuses.Active AndAlso u.Status <> UserStatuses.Active Then
                        ended = EndSessionsOf(conn, tx, id, old.Username, "Account set to " & u.Status)
                    End If
                    If approve Then MarkSignUpNotificationRead(conn, tx, id)
                    AuditService.Log(conn, tx, AuditService.Actions.Edit, UserRules.Table, id, oldV, newV,
                                     $"Edited user {old.Username}: {String.Join(", ", newV.Keys)}" &
                                     If(ended > 0, $" ({Formatters.Count(ended, "session", "sessions")} ended)", ""))
                    tx.Commit()
                    Return True
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1062
            Throw New UserActionException("That username or email is already in use.")
        Catch ex As MySqlException When ex.Number = 1644
            Throw New UserActionException(ex.Message)
        End Try
    End Function

#End Region

#Region "Status, unlock, reset, delete, sessions"

    ''' <summary>
    ''' Approve (Pending → Active), Activate (Inactive / Suspended → Active), Deactivate (→ Inactive) or
    ''' Suspend (Active → Suspended). action is one of AuditService.Actions.Approve / Activate / Deactivate / Suspend.
    ''' reason is optional (kept in the audit description).
    ''' </summary>
    Public Shared Sub ChangeStatus(id As Integer, action As String, Optional reason As String = Nothing)
        RequireAdmin("change account status")
        Dim target As String
        Select Case action
            Case AuditService.Actions.Approve, AuditService.Actions.Activate : target = UserStatuses.Active
            Case AuditService.Actions.Deactivate : target = UserStatuses.Inactive
            Case AuditService.Actions.Suspend : target = UserStatuses.Suspended
            Case Else : Throw New ArgumentException("Unknown status action: " & action, NameOf(action))
        End Select
        reason = If(reason, "").Trim()
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    RequireAdminInDb(conn, tx)
                    Dim old As UserRow = LockUser(conn, tx, id)
                    Select Case action
                        Case AuditService.Actions.Approve
                            If old.Status <> UserStatuses.Pending Then Throw New UserActionException($"{old.Username} is not waiting for approval (status: {old.Status}).")
                        Case AuditService.Actions.Activate
                            If old.Status = UserStatuses.Pending Then Throw New UserActionException($"{old.Username} is a new sign-up: use Approve.")
                            If old.Status = UserStatuses.Active Then Throw New UserActionException($"{old.Username} is already active.")
                        Case AuditService.Actions.Deactivate
                            If old.Status = UserStatuses.Inactive Then Throw New UserActionException($"{old.Username} is already inactive.")
                        Case AuditService.Actions.Suspend
                            If old.Status <> UserStatuses.Active Then Throw New UserActionException($"Only an active account can be suspended ({old.Username} is {old.Status}).")
                    End Select
                    If target <> UserStatuses.Active Then
                        If id = Me_() Then Throw New UserActionException("You can't deactivate or suspend your own account.")
                        If old.IsAdmin AndAlso old.Status = UserStatuses.Active Then RequireAnotherAdmin(conn, tx, id, action.ToLowerInvariant())
                    End If
                    Using cmd As New MySqlCommand(
                        "UPDATE users SET status = @s, approved_by = IF(@approve = 1, @me, approved_by), " &
                        "  approved_at = IF(@approve = 1, NOW(), approved_at) WHERE id = @id", conn, tx)
                        cmd.Parameters.AddWithValue("@s", target)
                        cmd.Parameters.AddWithValue("@approve", If(action = AuditService.Actions.Approve, 1, 0))
                        cmd.Parameters.AddWithValue("@me", Me_())
                        cmd.Parameters.AddWithValue("@id", id)
                        cmd.ExecuteNonQuery()
                    End Using
                    Dim ended As Integer = 0
                    If target <> UserStatuses.Active Then ended = EndSessionsOf(conn, tx, id, old.Username, $"Account set to {target}")
                    If action = AuditService.Actions.Approve Then MarkSignUpNotificationRead(conn, tx, id)
                    Dim newV As Dictionary(Of String, Object) = AuditService.Values("status", target)
                    If action = AuditService.Actions.Approve Then newV("approved_by") = Session.CurrentUser.Username
                    AuditService.Log(conn, tx, action, UserRules.Table, id, AuditService.Values("status", old.Status), newV,
                                     $"{action}: {old.Username} {old.Status} → {target}" &
                                     If(reason.Length > 0, ". Reason: " & reason, "") &
                                     If(ended > 0, $" ({Formatters.Count(ended, "session", "sessions")} ended)", ""))
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New UserActionException(ex.Message)
        End Try
    End Sub

    ''' <summary>Clears the lock: is_locked = 0, locked_at = NULL, failed_login_attempts = 0.</summary>
    Public Shared Sub Unlock(id As Integer)
        RequireAdmin("unlock accounts")
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                RequireAdminInDb(conn, tx)
                Dim old As UserRow = LockUser(conn, tx, id)
                If Not old.IsLocked AndAlso old.FailedLoginAttempts = 0 Then
                    Throw New UserActionException($"{old.Username} is not locked and has no failed log-in attempts.")
                End If
                Using cmd As New MySqlCommand("UPDATE users SET is_locked = 0, locked_at = NULL, failed_login_attempts = 0 WHERE id = @id", conn, tx)
                    cmd.Parameters.AddWithValue("@id", id)
                    cmd.ExecuteNonQuery()
                End Using
                AuditService.Log(conn, tx, AuditService.Actions.Unlock, UserRules.Table, id,
                                 AuditService.Values("is_locked", old.IsLocked, "locked_at", If(old.LockedAt.HasValue, CObj(old.LockedAt.Value), Nothing),
                                                     "failed_login_attempts", old.FailedLoginAttempts),
                                 AuditService.Values("is_locked", False, "locked_at", Nothing, "failed_login_attempts", 0),
                                 $"Unlocked {old.Username}" & If(old.IsLocked, $" (was locked after {old.FailedLoginAttempts} failed attempts)", " (cleared failed attempts)"))
                tx.Commit()
            End Using
        End Using
    End Sub

    ''' <summary>
    ''' Sets a temporary password the administrator gives to the user: must_change_password = 1 (the log-in screen
    ''' makes them choose their own), the lock is cleared, and their open sessions end. Not for your own account
    ''' (use My Account). The password itself is never logged.
    ''' </summary>
    Public Shared Sub ResetPassword(id As Integer, temporaryPassword As String)
        RequireAdmin("reset passwords")
        If id = Me_() Then Throw New UserActionException("To change your own password, use My Account.")
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                RequireAdminInDb(conn, tx)
                Dim old As UserRow = LockUser(conn, tx, id)
                Dim problem As String = AuthService.GetSettingsOrDefaults().GetPasswordPolicy().Problem(temporaryPassword, old.Username)
                If problem IsNot Nothing Then Throw New UserActionException("Temporary password: " & problem)
                Using cmd As New MySqlCommand(
                    "UPDATE users SET password_hash = @h, must_change_password = 1, password_changed_at = NOW(), " &
                    "  is_locked = 0, locked_at = NULL, failed_login_attempts = 0 WHERE id = @id", conn, tx)
                    cmd.Parameters.AddWithValue("@h", AuthService.HashPassword(temporaryPassword))
                    cmd.Parameters.AddWithValue("@id", id)
                    cmd.ExecuteNonQuery()
                End Using
                Dim ended As Integer = EndSessionsOf(conn, tx, id, old.Username, "Password reset by the administrator")
                AuditService.Log(conn, tx, AuditService.Actions.ResetPassword, UserRules.Table, id,
                                 AuditService.Values("must_change_password", old.MustChangePassword, "is_locked", old.IsLocked,
                                                     "failed_login_attempts", old.FailedLoginAttempts),
                                 AuditService.Values("must_change_password", True, "is_locked", False, "failed_login_attempts", 0),
                                 $"Temporary password set for {old.Username} by the administrator; they must change it at the next log-in" &
                                 If(ended > 0, $" ({Formatters.Count(ended, "session", "sessions")} ended)", ""))
                tx.Commit()
            End Using
        End Using
    End Sub

    ''' <summary>
    ''' "Delete user" = soft delete: is_deleted = 1, deleted_by / deleted_at, status Inactive, open sessions ended.
    ''' The row stays (audit_log, login_history, sessions and transactions point at it); its username and email
    ''' stay taken. Never your own account or the last active administrator.
    ''' </summary>
    Public Shared Sub DeleteUser(id As Integer, Optional reason As String = Nothing)
        RequireAdmin("delete users")
        If id = Me_() Then Throw New UserActionException("You can't delete your own account.")
        reason = If(reason, "").Trim()
        Try
            Using conn = Db.GetConnection()
                Using tx = conn.BeginTransaction()
                    RequireAdminInDb(conn, tx)
                    Dim old As UserRow = LockUser(conn, tx, id)
                    If old.IsAdmin AndAlso old.Status = UserStatuses.Active Then RequireAnotherAdmin(conn, tx, id, "delete")
                    Using cmd As New MySqlCommand(
                        "UPDATE users SET is_deleted = 1, deleted_by = @me, deleted_at = NOW(), status = @s WHERE id = @id", conn, tx)
                        cmd.Parameters.AddWithValue("@me", Me_())
                        cmd.Parameters.AddWithValue("@s", UserStatuses.Inactive)
                        cmd.Parameters.AddWithValue("@id", id)
                        cmd.ExecuteNonQuery()
                    End Using
                    Dim ended As Integer = EndSessionsOf(conn, tx, id, old.Username, "Account deleted")
                    AuditService.Log(conn, tx, AuditService.Actions.Delete, UserRules.Table, id,
                                     AuditService.Values("status", old.Status, "is_deleted", False),
                                     AuditService.Values("status", UserStatuses.Inactive, "is_deleted", True, "deleted_by", Session.CurrentUser.Username),
                                     $"Deleted user {old.Username} (soft delete: the account is kept for the records)" &
                                     If(reason.Length > 0, ". Reason: " & reason, "") &
                                     If(ended > 0, $" ({Formatters.Count(ended, "session", "sessions")} ended)", ""))
                    tx.Commit()
                End Using
            End Using
        Catch ex As MySqlException When ex.Number = 1644
            Throw New UserActionException(ex.Message)
        End Try
    End Sub

    ''' <summary>Ends one open session (its PC logs out within half a minute). Not your own: use Logout.</summary>
    Public Shared Sub EndSession(sessionId As Integer)
        RequireAdmin("end sessions")
        If sessionId = Session.SessionId AndAlso sessionId <> 0 Then Throw New UserActionException("This is your own session. Use Logout instead.")
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                RequireAdminInDb(conn, tx)
                Dim s As SessionRow = ReadSessions(conn, "WHERE s.id = @sid FOR UPDATE", tx, New MySqlParameter("@sid", sessionId)).FirstOrDefault()
                If s Is Nothing Then Throw New UserActionException("That session no longer exists.")
                If s.EndedAt.HasValue Then Throw New UserActionException($"That session already ended ({s.EndReason}).")
                EndOneSession(conn, tx, s.Id, s.UserId, s.Username, "Ended by the administrator")
                AuditService.Log(conn, tx, AuditService.Actions.EndSession, UserRules.Table, s.UserId,
                                 AuditService.Values("session_id", s.Id, "ended_at", Nothing),
                                 AuditService.Values("session_id", s.Id, "end_reason", SecurityRepository.SessionEndReasons.EndedByAdmin),
                                 $"Ended {s.Username}'s session on {If(s.MachineName.Length > 0, s.MachineName, "an unknown PC")} " &
                                 $"(started {s.StartedAt.ToString("MMM d, yyyy h:mm tt", Formatters.Culture)})")
                tx.Commit()
            End Using
        End Using
    End Sub

#End Region

#Region "Helpers"

    Private Shared Function Me_() As Integer
        Return Session.CurrentUser.Id
    End Function

    Private Shared Sub RequireAdmin(what As String)
        If Not Session.IsLoggedIn Then Throw New UserActionException("You are not logged in.")
        If Not Session.IsAdmin Then
            AppLog.Warn($"{Session.CurrentUser.Username} was refused: {what}; administrators only.")
            Throw New UserActionException("User Management is for the studio's administrator (owner) only.")
        End If
    End Sub

    ''' <summary>The acting account must still be an active administrator in the database (not only in this PC's Session).</summary>
    Private Shared Sub RequireAdminInDb(conn As MySqlConnection, tx As MySqlTransaction)
        Using cmd As New MySqlCommand("SELECT role = 'Administrator' AND status = 'Active' AND is_deleted = 0 FROM users WHERE id = @me", conn, tx)
            cmd.Parameters.AddWithValue("@me", Me_())
            Dim v As Object = cmd.ExecuteScalar()
            If v Is Nothing OrElse IsDBNull(v) OrElse Convert.ToInt32(v) <> 1 Then
                AppLog.Warn($"{Session.CurrentUser.Username} is no longer an active administrator in the database; refused.")
                Throw New UserActionException("Your account is no longer an active administrator. Log out and log in again.")
            End If
        End Using
    End Sub

    ''' <summary>Refuses when no OTHER active, non-deleted administrator exists.</summary>
    Private Shared Sub RequireAnotherAdmin(conn As MySqlConnection, tx As MySqlTransaction, id As Integer, verb As String)
        Using cmd As New MySqlCommand(
            "SELECT COUNT(*) FROM users WHERE id <> @id AND role = 'Administrator' AND status = 'Active' AND is_deleted = 0 FOR UPDATE", conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            If Convert.ToInt32(cmd.ExecuteScalar()) = 0 Then
                Throw New UserActionException($"You can't {verb} the only active administrator: the studio would have no one to manage it. " &
                                              "Make another administrator active first.")
            End If
        End Using
    End Sub

    ''' <summary>Locks the row for the transaction and reads it. Refuses missing and deleted accounts.</summary>
    Private Shared Function LockUser(conn As MySqlConnection, tx As MySqlTransaction, id As Integer) As UserRow
        Using cmd As New MySqlCommand("SELECT id FROM users WHERE id = @id FOR UPDATE", conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            cmd.ExecuteScalar()
        End Using
        Dim u As UserRow = ReadUser(conn, tx, id)
        If u Is Nothing Then Throw New UserActionException("That account no longer exists.")
        If u.IsDeleted Then Throw New UserActionException($"{u.Username} was deleted. Deleted accounts can't be changed.")
        Return u
    End Function

    Private Shared Function ReadUser(conn As MySqlConnection, tx As MySqlTransaction, id As Integer) As UserRow
        Using cmd As New MySqlCommand(UserSelect & "WHERE u.id = @id", conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Using r = cmd.ExecuteReader()
                Return If(r.Read(), MapUser(r), Nothing)
            End Using
        End Using
    End Function

    Private Shared Function ReadSessions(conn As MySqlConnection, where As String, Optional tx As MySqlTransaction = Nothing,
                                         Optional p As MySqlParameter = Nothing) As List(Of SessionRow)
        Dim list As New List(Of SessionRow)
        Using cmd As New MySqlCommand(SessionSelect & where, conn, tx)
            If p IsNot Nothing Then cmd.Parameters.Add(p)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New SessionRow With {
                        .Id = r.GetInt32("id"),
                        .UserId = r.GetInt32("user_id"),
                        .Username = r.GetString("username"),
                        .FullName = r.GetString("full_name"),
                        .Role = r.GetString("role"),
                        .MachineName = r.GetString("machine_name"),
                        .StartedAt = r.GetDateTime("started_at"),
                        .LastActivityAt = r.GetDateTime("last_activity_at"),
                        .EndedAt = NullableDate(r, "ended_at"),
                        .EndReason = r.GetString("end_reason")})
                End While
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Ends every open session of a user (Ended by Admin) with a login_history row each. Returns how many.</summary>
    Private Shared Function EndSessionsOf(conn As MySqlConnection, tx As MySqlTransaction, userId As Integer, username As String, details As String) As Integer
        Dim ids As New List(Of Integer)
        Using cmd As New MySqlCommand("SELECT id FROM user_sessions WHERE user_id = @uid AND ended_at IS NULL FOR UPDATE", conn, tx)
            cmd.Parameters.AddWithValue("@uid", userId)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    ids.Add(r.GetInt32(0))
                End While
            End Using
        End Using
        For Each sid In ids
            EndOneSession(conn, tx, sid, userId, username, details)
        Next
        Return ids.Count
    End Function

    Private Shared Sub EndOneSession(conn As MySqlConnection, tx As MySqlTransaction, sessionId As Integer, userId As Integer, username As String, details As String)
        Using cmd As New MySqlCommand(
            "UPDATE user_sessions SET ended_at = GREATEST(NOW(), started_at), end_reason = @r, ended_by = @me WHERE id = @id AND ended_at IS NULL", conn, tx)
            cmd.Parameters.AddWithValue("@r", SecurityRepository.SessionEndReasons.EndedByAdmin)
            cmd.Parameters.AddWithValue("@me", Me_())
            cmd.Parameters.AddWithValue("@id", sessionId)
            cmd.ExecuteNonQuery()
        End Using
        Using cmd As New MySqlCommand(
            "INSERT INTO login_history (user_id, username, event_type, session_id, machine_name, details) VALUES (@uid, @u, @ev, @sid, @m, @d)", conn, tx)
            cmd.Parameters.AddWithValue("@uid", userId)
            cmd.Parameters.AddWithValue("@u", username)
            cmd.Parameters.AddWithValue("@ev", SecurityRepository.LoginEvents.SessionEnded)
            cmd.Parameters.AddWithValue("@sid", sessionId)
            cmd.Parameters.AddWithValue("@m", Left(Environment.MachineName, 100))
            cmd.Parameters.AddWithValue("@d", Left($"{details} (by {Session.CurrentUser.Username})", 255))
            cmd.ExecuteNonQuery()
        End Using
    End Sub

    Private Shared Sub MarkSignUpNotificationRead(conn As MySqlConnection, tx As MySqlTransaction, userId As Integer)
        Using cmd As New MySqlCommand(
            "UPDATE notifications SET is_read = 1, read_by = @me, read_at = NOW() WHERE dedupe_key = @k AND is_read = 0", conn, tx)
            cmd.Parameters.AddWithValue("@me", Me_())
            cmd.Parameters.AddWithValue("@k", "signup:" & userId)
            cmd.ExecuteNonQuery()
        End Using
    End Sub

    ''' <summary>Trims and checks Add / Edit input. Throws UserActionException with a message for the user.</summary>
    Friend Shared Function Normalize(input As UserInput) As UserInput
        If input Is Nothing Then Throw New ArgumentNullException(NameOf(input))
        Dim u As New UserInput With {
            .FullName = If(input.FullName, "").Trim(),
            .Username = If(input.Username, "").Trim(),
            .Email = If(input.Email, "").Trim(),
            .ContactNo = If(input.ContactNo, "").Trim(),
            .Role = If(input.Role, "").Trim(),
            .Status = If(input.Status, "").Trim()}
        If u.FullName.Length < 2 Then Throw New UserActionException("Enter the full name.")
        If u.FullName.Length > UserRules.MaxFullName Then Throw New UserActionException($"The full name is too long ({UserRules.MaxFullName} characters at most).")
        If Not Validators.IsValidUsername(u.Username) Then
            Throw New UserActionException("Usernames are 3-50 characters: letters, numbers, dot, underscore or hyphen.")
        End If
        If Not Validators.IsValidEmail(u.Email) Then Throw New UserActionException("Enter a valid email address.")
        If Not UserRules.IsValidContact(u.ContactNo) Then
            Throw New UserActionException($"Enter a contact number of at least 7 digits ({UserRules.MaxContact} characters at most; digits, spaces, + - ( )).")
        End If
        If Not UserRules.Roles.Contains(u.Role) Then Throw New UserActionException("Choose a role: Administrator or Staff.")
        If Not UserRules.Statuses.Contains(u.Status) Then Throw New UserActionException("Choose an account status.")
        Return u
    End Function

    ''' <summary>Username and email are unique across every account, deleted ones included.</summary>
    Private Shared Sub CheckUnique(conn As MySqlConnection, tx As MySqlTransaction, u As UserInput, exceptId As Integer)
        Using cmd As New MySqlCommand(
            "SELECT SUM(username = @u), SUM(email = @e) FROM users WHERE id <> @id AND (username = @u OR email = @e)", conn, tx)
            cmd.Parameters.AddWithValue("@u", u.Username)
            cmd.Parameters.AddWithValue("@e", u.Email)
            cmd.Parameters.AddWithValue("@id", exceptId)
            Using r = cmd.ExecuteReader()
                r.Read()
                If Not r.IsDBNull(0) AndAlso Convert.ToInt32(r(0)) > 0 Then Throw New UserActionException("That username is already taken (deleted accounts keep theirs).")
                If Not r.IsDBNull(1) AndAlso Convert.ToInt32(r(1)) > 0 Then Throw New UserActionException("Another account already uses this email address.")
            End Using
        End Using
    End Sub

    Private Shared Sub AddIfChanged(oldV As Dictionary(Of String, Object), newV As Dictionary(Of String, Object), key As String, a As String, b As String)
        If String.Equals(If(a, ""), If(b, ""), StringComparison.Ordinal) Then Return
        oldV(key) = NullIfEmpty(a)
        newV(key) = NullIfEmpty(b)
    End Sub

    Private Shared Function NullIfEmpty(s As String) As Object
        Return If(String.IsNullOrEmpty(s), Nothing, CObj(s))
    End Function

    Private Shared Function LikePattern(q As String) As String
        Return "%" & If(q, "").Replace("\", "\\").Replace("%", "\%").Replace("_", "\_") & "%"
    End Function

    Private Shared Function Left(s As String, n As Integer) As String
        s = If(s, "")
        Return If(s.Length <= n, s, s.Substring(0, n))
    End Function

    Private Shared Function NullableDate(r As MySqlDataReader, column As String) As DateTime?
        Dim i As Integer = r.GetOrdinal(column)
        Return If(r.IsDBNull(i), CType(Nothing, DateTime?), r.GetDateTime(i))
    End Function

    Private Shared Function MapUser(r As MySqlDataReader) As UserRow
        Return New UserRow With {
            .Id = r.GetInt32("id"),
            .FullName = r.GetString("full_name"),
            .Username = r.GetString("username"),
            .Email = r.GetString("email"),
            .ContactNo = r.GetString("contact_no"),
            .Role = r.GetString("role"),
            .Status = r.GetString("status"),
            .IsLocked = r.GetBoolean("is_locked"),
            .LockedAt = NullableDate(r, "locked_at"),
            .FailedLoginAttempts = r.GetInt32("failed_login_attempts"),
            .LastLoginAt = NullableDate(r, "last_login_at"),
            .MustChangePassword = r.GetBoolean("must_change_password"),
            .PasswordChangedAt = NullableDate(r, "password_changed_at"),
            .CreatedAt = r.GetDateTime("created_at"),
            .CreatedByName = r.GetString("created_by_name"),
            .ApprovedAt = NullableDate(r, "approved_at"),
            .ApprovedByName = r.GetString("approved_by_name"),
            .IsDeleted = r.GetBoolean("is_deleted"),
            .DeletedAt = NullableDate(r, "deleted_at"),
            .DeletedByName = r.GetString("deleted_by_name"),
            .ActiveSessions = Convert.ToInt32(r("active_sessions"))}
    End Function

#End Region

End Class
