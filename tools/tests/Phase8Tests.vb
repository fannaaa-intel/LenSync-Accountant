Imports System.Collections.Generic
Imports System.Linq
Imports System.Reflection
Imports System.Text
Imports System.Threading
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient

' Phase 8 checks (User Management + My Account) against the TEST database (run.ps1 rebuilds it from schema.sql +
' seed.sql first). Every action goes through the real repositories / services; log-ins go through AuthService.Login.
'   1. staff are refused every User Management call (and the screen, and its exports); nothing changes
'   2. add user: checks, temporary password (BCrypt, must change at first log-in), audit row
'   3. approve / activate / deactivate / suspend, with sessions ended and audit rows
'   4. edit: only changed fields audited, own role / status locked, Pending only for sign-ups
'   5. last-administrator protection (app rules, stale admin session, the database triggers)
'   6. unlock and admin password reset (must_change_password, the log-in enforces it)
'   7. sessions: End session, the session watcher's check, own session refused
'   8. soft delete only (row kept, can't log in, username stays taken, no hard DELETE)
'   9. audit rows: every change has one, never a hash or a temporary password; the activity log search
'  10. My Account: own profile and password
' Exit code = failures.
Module Phase8Tests
    Private _passed As Integer
    Private _failed As Integer
    Private _settings As StudioSettings

    <STAThread>
    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: these tests change data. Point the config at a *_test database.")
            Environment.Exit(99)
        End If
        Dim watchdog As New Thread(Sub()
                                       Thread.Sleep(TimeSpan.FromMinutes(4))
                                       Console.WriteLine("FAILED: Phase 8 tests timed out after 4 minutes")
                                       Console.Out.Flush()
                                       Environment.Exit(98)
                                   End Sub) With {.IsBackground = True}
        watchdog.Start()
        Try
            _settings = AuthService.GetSettingsOrDefaults()
            RunAll()
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Sub RunAll()
        Dim admin As User = UserRepository.GetByUsername("admin")
        Dim staff1 As User = UserRepository.GetByUsername("staff1")
        Dim staff2 As User = UserRepository.GetByUsername("staff2")
        Dim staff3 As User = UserRepository.GetByUsername("staff3")
        Dim policy As PasswordPolicy = _settings.GetPasswordPolicy()
        Dim maxFailed As Integer = Math.Max(1, _settings.MaxFailedLogins)
        Console.WriteLine($"   password rules: {policy.Describe()}  max failed log-ins: {maxFailed}")

        ' ---------------------------------------------------------------------------------------------
        Section("1. Staff are refused User Management (screen, every repository call, exports)")
        LogIn(staff1)
        Dim before As String = UsersFingerprint()
        Dim auditBefore As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log")
        Dim newInput As New UserInput With {.FullName = "Hacker Staff", .Username = "hack1", .Email = "hack1@example.com", .Role = "Administrator", .Status = "Active"}
        Dim refusals As New Dictionary(Of String, Action) From {
            {"LoadPage", Sub() UserManagementRepository.LoadPage()},
            {"GetUser", Sub() UserManagementRepository.GetUser(admin.Id)},
            {"AddUser", Sub() UserManagementRepository.AddUser(newInput, "Temp@12345")},
            {"UpdateUser (make self admin)", Sub() UserManagementRepository.UpdateUser(staff1.Id, New UserInput With {.FullName = staff1.FullName, .Username = staff1.Username, .Email = staff1.Email, .Role = "Administrator", .Status = "Active"})},
            {"Approve", Sub() UserManagementRepository.ChangeStatus(staff3.Id, AuditService.Actions.Approve)},
            {"Deactivate admin", Sub() UserManagementRepository.ChangeStatus(admin.Id, AuditService.Actions.Deactivate)},
            {"Unlock", Sub() UserManagementRepository.Unlock(staff2.Id)},
            {"ResetPassword", Sub() UserManagementRepository.ResetPassword(admin.Id, "Temp@12345")},
            {"DeleteUser", Sub() UserManagementRepository.DeleteUser(staff2.Id)},
            {"EndSession", Sub() UserManagementRepository.EndSession(4)},
            {"GetActiveSessions", Sub() UserManagementRepository.GetActiveSessions()},
            {"GetLoginHistory", Sub() UserManagementRepository.GetLoginHistory(New LoginHistoryFilter())},
            {"GetPasswordResets", Sub() UserManagementRepository.GetPasswordResets()},
            {"SearchAudit", Sub() UserManagementRepository.SearchAudit(New AuditFilter())},
            {"GetAuditOptions", Sub() UserManagementRepository.GetAuditOptions()}}
        Dim notRefused As New List(Of String)
        For Each kv In refusals
            Dim msg As String = ExpectRefused(kv.Value)
            If msg Is Nothing OrElse Not msg.Contains("administrator") Then notRefused.Add(kv.Key & ": " & If(msg, "not refused"))
        Next
        Check($"all {refusals.Count} UserManagementRepository calls refuse staff (UserActionException, ""administrator only"")", notRefused.Count = 0, String.Join("; ", notRefused))
        Check("…and nothing changed: users table and audit_log as before", UsersFingerprint() = before AndAlso Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log") = auditBefore)
        Check("AppScreens: Users is admin-only and refused for staff; My Account is open to staff",
              AppScreens.IsAdminOnly(AppScreen.Users) AndAlso Not AppScreens.CanOpen(AppScreen.Users) AndAlso AppScreens.CanOpen(AppScreen.MyAccount) AndAlso
              AppScreens.Phase(AppScreen.Users) = 0 AndAlso AppScreens.Phase(AppScreen.MyAccount) = 0)
        Using um As New ucUserManagement(Nothing, "Test")
            Check("ucUserManagement re-checks the role when it opens: refused for staff", Not um.IsAllowed)
            Dim t As ExportTable = um.BuildExportTable(ucUserManagement.Tab.Activity)
            Check("its activity-log export is admin-only with SourceTable audit_log; ExportService refuses staff",
                  t.RequiresAdmin AndAlso t.SourceTable = "audit_log" AndAlso ExpectRefused(Sub() ExportService.CheckAllowed(t)) IsNot Nothing)
            Dim tu As ExportTable = um.BuildExportTable(ucUserManagement.Tab.Users)
            Dim tl As ExportTable = um.BuildExportTable(ucUserManagement.Tab.Security)
            Check("users list and login history exports: RequiresAdmin, SourceTable users / login_history",
                  tu.RequiresAdmin AndAlso tu.SourceTable = "users" AndAlso tl.RequiresAdmin AndAlso tl.SourceTable = "login_history")
        End Using

        ' ---------------------------------------------------------------------------------------------
        Section("2. Add user (admin): checks, temporary password, must change at first log-in")
        LogIn(admin)
        Dim page As UserPageData = UserManagementRepository.LoadPage()
        Check($"counts from the seed: total {page.Total}, active {page.CountStatus("Active")}, pending {page.CountStatus("Pending")}, 1 open session",
              page.Total = 4 AndAlso page.CountStatus("Active") = 3 AndAlso page.CountStatus("Pending") = 1 AndAlso page.ActiveSessions.Count = 1)
        Using um As New ucUserManagement(Nothing, "Test")
            Check("the admin is allowed on the screen", um.IsAllowed)
        End Using
        Dim tmp As String = UserRules.NewTemporaryPassword(policy, "mia")
        Check("generated temporary passwords meet the password rules (50 of 50, 12+ characters)",
              Enumerable.Range(1, 50).All(Function(i)
                                              Dim p As String = UserRules.NewTemporaryPassword(policy, "mia")
                                              Return policy.Problem(p, "mia") Is Nothing AndAlso p.Length >= 12
                                          End Function))
        Dim mia As New UserInput With {.FullName = "Mia Santos", .Username = "mia", .Email = "mia@example.com", .ContactNo = "0917 555 0101", .Role = "Staff", .Status = "Active"}
        Dim bad As New List(Of String)
        For Each c In New Tuple(Of String, UserInput, String)() {
            Tuple.Create("bad email", Clone(mia, Sub(x) x.Email = "mia@"), tmp),
            Tuple.Create("bad username", Clone(mia, Sub(x) x.Username = "m i"), tmp),
            Tuple.Create("bad contact", Clone(mia, Sub(x) x.ContactNo = "12ab"), tmp),
            Tuple.Create("taken username", Clone(mia, Sub(x) x.Username = "staff1"), tmp),
            Tuple.Create("taken email", Clone(mia, Sub(x) x.Email = "staff2@example.com"), tmp),
            Tuple.Create("bad role", Clone(mia, Sub(x) x.Role = "Owner"), tmp),
            Tuple.Create("starts suspended", Clone(mia, Sub(x) x.Status = "Suspended"), tmp),
            Tuple.Create("weak password", mia, "short"),
            Tuple.Create("password contains username", mia, "Mia@123456")}
            If ExpectRefused(Sub() UserManagementRepository.AddUser(c.Item2, c.Item3)) Is Nothing Then bad.Add(c.Item1)
        Next
        Check("refused: bad email / username / contact, taken username / email, unknown role, Suspended, weak password, password with the username",
              bad.Count = 0, String.Join(", ", bad))
        Dim miaId As Integer = UserManagementRepository.AddUser(mia, tmp)
        Dim miaRow As Dictionary(Of String, Object) = Row1($"SELECT * FROM users WHERE id = {miaId}")
        Check("saved: Active Staff, must_change_password = 1, created_by and approved_by = admin, BCrypt hash of the temporary password",
              CStr(miaRow("status")) = "Active" AndAlso CStr(miaRow("role")) = "Staff" AndAlso CInt(miaRow("must_change_password")) = 1 AndAlso
              CInt(miaRow("created_by")) = admin.Id AndAlso CInt(miaRow("approved_by")) = admin.Id AndAlso
              CStr(miaRow("password_hash")).StartsWith("$2") AndAlso BCrypt.Net.BCrypt.Verify(tmp, CStr(miaRow("password_hash"))))
        Dim addAudit As Dictionary(Of String, Object) = LastAudit(miaId)
        Check("audit row: Add on users #id by admin, new values without the password",
              addAudit IsNot Nothing AndAlso CStr(addAudit("action")) = "Add" AndAlso CStr(addAudit("username")) = "admin" AndAlso
              CStr(addAudit("new_values")).Contains("""must_change_password"":true") AndAlso Not CStr(addAudit("new_values")).Contains(tmp))
        Dim lr As LoginResult = AuthService.Login("mia", tmp)
        Check("the new user logs in with the temporary password and is made to change it (MustChangePassword)",
              lr.Status = LoginStatus.Success AndAlso lr.User.MustChangePassword)
        Dim ch As ActionResult = AuthService.ChangeTemporaryPassword("Front#Desk2026")
        AuthService.Logout(LogoutKind.UserLogout)
        Check("…changing it clears must_change_password", ch.Ok AndAlso Scalar(Of Integer)($"SELECT must_change_password FROM users WHERE id = {miaId}") = 0)

        ' ---------------------------------------------------------------------------------------------
        Section("3. Approve, activate, deactivate, suspend")
        LogIn(admin)
        Check("staff3 (Pending) can't log in before approval", AuthService.Login("staff3", "Staff@123").Status = LoginStatus.Pending)
        LogIn(admin)
        Check("Activate on a Pending sign-up is refused (use Approve)", ExpectRefused(Sub() UserManagementRepository.ChangeStatus(staff3.Id, AuditService.Actions.Activate)) IsNot Nothing)
        UserManagementRepository.ChangeStatus(staff3.Id, AuditService.Actions.Approve)
        Dim s3 As Dictionary(Of String, Object) = Row1($"SELECT status, approved_by, approved_at FROM users WHERE id = {staff3.Id}")
        Check("Approve: Active, approved_by = admin, approved_at set; the sign-up notification is marked read",
              CStr(s3("status")) = "Active" AndAlso CInt(s3("approved_by")) = admin.Id AndAlso Not IsDBNull(s3("approved_at")) AndAlso
              Scalar(Of Integer)("SELECT is_read FROM notifications WHERE dedupe_key = 'signup:" & staff3.Id & "'") = 1)
        Dim apA As Dictionary(Of String, Object) = LastAudit(staff3.Id)
        Check("audit: Approve, status Pending → Active", CStr(apA("action")) = "Approve" AndAlso CStr(apA("old_values")).Contains("Pending") AndAlso CStr(apA("new_values")).Contains("Active"))
        Check("Approve again is refused (not pending)", ExpectRefused(Sub() UserManagementRepository.ChangeStatus(staff3.Id, AuditService.Actions.Approve)) IsNot Nothing)
        Check("after approval staff3 can log in", AuthService.Login("staff3", "Staff@123").Status = LoginStatus.Success)
        AuthService.Logout(LogoutKind.UserLogout)
        LogIn(admin)
        ' staff1 has the seeded open session 4.
        UserManagementRepository.ChangeStatus(staff1.Id, AuditService.Actions.Suspend, "suspicious log-ins")
        Dim s1 As Dictionary(Of String, Object) = Row1($"SELECT status FROM users WHERE id = {staff1.Id}")
        Dim sess4 As Dictionary(Of String, Object) = Row1("SELECT ended_at, end_reason, ended_by FROM user_sessions WHERE id = 4")
        Check("Suspend: status Suspended and the open session is ended (Ended by Admin, ended_by = admin) with a Session Ended log-in row",
              CStr(s1("status")) = "Suspended" AndAlso Not IsDBNull(sess4("ended_at")) AndAlso CStr(sess4("end_reason")) = "Ended by Admin" AndAlso
              CInt(sess4("ended_by")) = admin.Id AndAlso Scalar(Of Integer)("SELECT COUNT(*) FROM login_history WHERE session_id = 4 AND event_type = 'Session Ended'") = 1)
        Check("audit: Suspend with the reason in the description", CStr(LastAudit(staff1.Id)("description")).Contains("suspicious log-ins"))
        Check("a suspended account can't log in", AuthService.Login("staff1", "Staff@123").Status = LoginStatus.Suspended)
        LogIn(admin)
        Check("Suspend needs an Active account (suspending again is refused)", ExpectRefused(Sub() UserManagementRepository.ChangeStatus(staff1.Id, AuditService.Actions.Suspend)) IsNot Nothing)
        UserManagementRepository.ChangeStatus(staff1.Id, AuditService.Actions.Activate)
        UserManagementRepository.ChangeStatus(staff3.Id, AuditService.Actions.Deactivate)
        Check("Activate (Suspended → Active) and Deactivate (Active → Inactive)",
              Scalar(Of String)($"SELECT status FROM users WHERE id = {staff1.Id}") = "Active" AndAlso Scalar(Of String)($"SELECT status FROM users WHERE id = {staff3.Id}") = "Inactive")
        Check("an inactive account can't log in", AuthService.Login("staff3", "Staff@123").Status = LoginStatus.Inactive)
        LogIn(admin)

        ' ---------------------------------------------------------------------------------------------
        Section("4. Edit user")
        Dim e1 As New UserInput With {.FullName = "Mia S. Santos", .Username = "mia", .Email = "mia@example.com", .ContactNo = "0917 555 0101", .Role = "Staff", .Status = "Active"}
        Check("Edit returns True and audits only the changed field (full_name old → new)",
              UserManagementRepository.UpdateUser(miaId, e1) AndAlso CStr(LastAudit(miaId)("new_values")) = "{""full_name"":""Mia S. Santos""}" AndAlso
              CStr(LastAudit(miaId)("old_values")) = "{""full_name"":""Mia Santos""}")
        Dim auditCount As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log")
        Check("saving without changes returns False and writes no audit row",
              Not UserManagementRepository.UpdateUser(miaId, e1) AndAlso Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log") = auditCount)
        Check("Edit refuses an email used by another account",
              ExpectRefused(Sub() UserManagementRepository.UpdateUser(miaId, Clone(e1, Sub(x) x.Email = "staff1@example.com"))) IsNot Nothing)
        Check("Edit refuses moving an account back to Pending",
              ExpectRefused(Sub() UserManagementRepository.UpdateUser(miaId, Clone(e1, Sub(x) x.Status = "Pending"))) IsNot Nothing)
        Dim adminSelf As New UserInput With {.FullName = admin.FullName, .Username = "admin", .Email = admin.Email, .Role = "Staff", .Status = "Active"}
        Check("the admin can't change their own role or status in Edit",
              ExpectRefused(Sub() UserManagementRepository.UpdateUser(admin.Id, adminSelf)) IsNot Nothing AndAlso
              ExpectRefused(Sub() UserManagementRepository.UpdateUser(admin.Id, Clone(adminSelf, Sub(x)
                                                                                                    x.Role = "Administrator"
                                                                                                    x.Status = "Inactive"
                                                                                                End Sub))) IsNot Nothing)

        ' ---------------------------------------------------------------------------------------------
        Section("5. Never without an active administrator")
        Dim selfRefusals As New List(Of String)
        If ExpectRefused(Sub() UserManagementRepository.ChangeStatus(admin.Id, AuditService.Actions.Deactivate)) Is Nothing Then selfRefusals.Add("deactivate")
        If ExpectRefused(Sub() UserManagementRepository.ChangeStatus(admin.Id, AuditService.Actions.Suspend)) Is Nothing Then selfRefusals.Add("suspend")
        If ExpectRefused(Sub() UserManagementRepository.DeleteUser(admin.Id)) Is Nothing Then selfRefusals.Add("delete")
        If ExpectRefused(Sub() UserManagementRepository.ResetPassword(admin.Id, "Temp@98765x")) Is Nothing Then selfRefusals.Add("reset (use My Account)")
        Check("the admin can't deactivate, suspend, delete or reset their own account", selfRefusals.Count = 0, String.Join(", ", selfRefusals))
        Check("trigger: a direct UPDATE that deactivates the only active administrator is refused",
              SqlRefused($"UPDATE users SET status = 'Inactive' WHERE id = {admin.Id}").Contains("only active administrator"))
        Check("trigger: demoting or soft-deleting the only active administrator is refused too",
              SqlRefused($"UPDATE users SET role = 'Staff' WHERE id = {admin.Id}").Length > 0 AndAlso
              SqlRefused($"UPDATE users SET is_deleted = 1, deleted_at = NOW(), deleted_by = {admin.Id} WHERE id = {admin.Id}").Length > 0)
        ' A second administrator: then the first one can be deactivated (by the second), but not the other way round once alone.
        Dim admin2Id As Integer = UserManagementRepository.AddUser(New UserInput With {.FullName = "Second Owner", .Username = "owner2", .Email = "owner2@example.com", .Role = "Administrator", .Status = "Active"},
                                                                  UserRules.NewTemporaryPassword(policy, "owner2"))
        Dim admin2 As User = UserRepository.GetById(admin2Id)
        LogIn(admin2)
        UserManagementRepository.ChangeStatus(admin.Id, AuditService.Actions.Deactivate, "test")
        Check("with a second active administrator, the first can be deactivated", Scalar(Of String)($"SELECT status FROM users WHERE id = {admin.Id}") = "Inactive")
        LogIn(admin)   ' the old window of the now-inactive admin
        Dim stale As String = ExpectRefused(Sub() UserManagementRepository.ChangeStatus(admin2Id, AuditService.Actions.Deactivate))
        Check("a stale admin session (account now inactive in the database) is refused even though Session says admin",
              stale IsNot Nothing AndAlso stale.Contains("no longer an active administrator") AndAlso Scalar(Of String)($"SELECT status FROM users WHERE id = {admin2Id}") = "Active")
        Check("trigger: owner2 is now the only active administrator: a direct UPDATE can't deactivate it",
              SqlRefused($"UPDATE users SET status = 'Suspended' WHERE id = {admin2Id}").Length > 0)
        LogIn(admin2)
        Check("owner2 can't demote itself either", ExpectRefused(Sub() UserManagementRepository.UpdateUser(admin2Id,
              New UserInput With {.FullName = "Second Owner", .Username = "owner2", .Email = "owner2@example.com", .Role = "Staff", .Status = "Active"})) IsNot Nothing)
        UserManagementRepository.ChangeStatus(admin.Id, AuditService.Actions.Activate)
        LogIn(admin)
        UserManagementRepository.UpdateUser(admin2Id, New UserInput With {.FullName = "Second Owner", .Username = "owner2", .Email = "owner2@example.com", .Role = "Staff", .Status = "Active"})
        Check("admin active again; owner2 demoted to Staff (another admin existed)",
              Scalar(Of String)($"SELECT status FROM users WHERE id = {admin.Id}") = "Active" AndAlso Scalar(Of String)($"SELECT role FROM users WHERE id = {admin2Id}") = "Staff")

        ' ---------------------------------------------------------------------------------------------
        Section("6. Unlock and admin password reset")
        Session_Clear()
        For i As Integer = 1 To maxFailed + 1
            AuthService.Login("staff2", "WrongPass#" & i)
        Next
        Dim locked As Dictionary(Of String, Object) = Row1($"SELECT is_locked, locked_at, failed_login_attempts FROM users WHERE id = {staff2.Id}")
        Check($"staff2 locked after {maxFailed} wrong passwords; the right one is refused while locked",
              CInt(locked("is_locked")) = 1 AndAlso Not IsDBNull(locked("locked_at")) AndAlso AuthService.Login("staff2", "Staff@123").Status = LoginStatus.Locked)
        LogIn(admin)
        Dim pageL As UserPageData = UserManagementRepository.LoadPage()
        Check("User Management lists it as locked (Locked count 1, Locked filter)",
              pageL.Locked = 1 AndAlso pageL.Users.Single(Function(u) u.Id = staff2.Id).MatchesStatus(UserRules.FilterLocked))
        UserManagementRepository.Unlock(staff2.Id)
        Dim unl As Dictionary(Of String, Object) = Row1($"SELECT is_locked, locked_at, failed_login_attempts FROM users WHERE id = {staff2.Id}")
        Check("Unlock clears is_locked, locked_at and failed_login_attempts",
              CInt(unl("is_locked")) = 0 AndAlso IsDBNull(unl("locked_at")) AndAlso CInt(unl("failed_login_attempts")) = 0)
        Check("audit: Unlock, is_locked true → false", CStr(LastAudit(staff2.Id)("action")) = "Unlock" AndAlso CStr(LastAudit(staff2.Id)("old_values")).Contains("""is_locked"":true"))
        Check("Unlock again is refused (nothing to unlock)", ExpectRefused(Sub() UserManagementRepository.Unlock(staff2.Id)) IsNot Nothing)
        Check("staff2 logs in again with the old password", AuthService.Login("staff2", "Staff@123").Status = LoginStatus.Success)
        Dim s2Session As Integer = Session.SessionId
        LogIn(admin)
        Check("Reset password refuses a weak temporary password", ExpectRefused(Sub() UserManagementRepository.ResetPassword(staff2.Id, "abc")) IsNot Nothing)
        Dim tmp2 As String = UserRules.NewTemporaryPassword(policy, "staff2")
        UserManagementRepository.ResetPassword(staff2.Id, tmp2)
        Dim rs As Dictionary(Of String, Object) = Row1($"SELECT must_change_password, is_locked, password_hash FROM users WHERE id = {staff2.Id}")
        Check("Reset: must_change_password = 1, unlocked, new BCrypt hash; staff2's open session is ended",
              CInt(rs("must_change_password")) = 1 AndAlso CInt(rs("is_locked")) = 0 AndAlso BCrypt.Net.BCrypt.Verify(tmp2, CStr(rs("password_hash"))) AndAlso
              Not IsDBNull(Scalar(Of Object)($"SELECT ended_at FROM user_sessions WHERE id = {s2Session}")))
        Dim resetA As Dictionary(Of String, Object) = LastAudit(staff2.Id)
        Check("audit: Reset Password row without the password or hash",
              CStr(resetA("action")) = "Reset Password" AndAlso Not (CStr(resetA("old_values")) & CStr(resetA("new_values")) & CStr(resetA("description"))).Contains(tmp2))
        Check("the old password stops working", AuthService.Login("staff2", "Staff@123").Status = LoginStatus.InvalidCredentials)
        Dim lr2 As LoginResult = AuthService.Login("staff2", tmp2)
        Check("the temporary one logs in with MustChangePassword (the log-in screen forces frmChangePassword)", lr2.Status = LoginStatus.Success AndAlso lr2.User.MustChangePassword)
        AuthService.ChangeTemporaryPassword("Paolo#Edits2026")
        AuthService.Logout(LogoutKind.UserLogout)

        ' ---------------------------------------------------------------------------------------------
        Section("7. Sessions: End session and the session watcher")
        Check("staff1 logs in (a session row opens)", AuthService.Login("staff1", "Staff@123").Status = LoginStatus.Success)
        Dim sid As Integer = Session.SessionId
        Dim stOk As SessionState = SecurityRepository.CheckSession(sid)
        Check("the watcher's check on a live session: no log-out", stOk.Exists AndAlso Not stOk.MustLogOut("Staff"))
        Session_Clear()
        LogIn(admin)
        Check("the session is listed as open", UserManagementRepository.GetActiveSessions().Any(Function(s) s.Id = sid))
        UserManagementRepository.EndSession(sid)
        Dim st As SessionState = SecurityRepository.CheckSession(sid)
        Check("End session: ended (Ended by Admin); the watcher on that PC now logs out", st.Ended AndAlso st.EndReason = "Ended by Admin" AndAlso st.MustLogOut("Staff"))
        Check("a Session Ended log-in row and an End Session audit row on users #staff1",
              Scalar(Of Integer)($"SELECT COUNT(*) FROM login_history WHERE session_id = {sid} AND event_type = 'Session Ended'") = 1 AndAlso
              CStr(LastAudit(staff1.Id)("action")) = "End Session")
        Check("ending it again is refused", ExpectRefused(Sub() UserManagementRepository.EndSession(sid)) IsNot Nothing)
        Dim live As New SessionState With {.Exists = True, .UserStatus = "Active", .UserRole = "Staff"}
        Check("the watcher also logs out when the role changed or the account is no longer Active / deleted",
              live.MustLogOut("Administrator") AndAlso Not live.MustLogOut("Staff") AndAlso
              New SessionState With {.Exists = True, .UserStatus = "Suspended", .UserRole = "Staff"}.MustLogOut("Staff") AndAlso
              New SessionState With {.Exists = True, .UserStatus = "Active", .UserRole = "Staff", .UserDeleted = True}.MustLogOut("Staff"))
        Dim adminLogin As LoginResult = AuthService.Login("admin", "Admin@123")
        Check("the admin can't end their own session (use Logout)",
              adminLogin.Status = LoginStatus.Success AndAlso ExpectRefused(Sub() UserManagementRepository.EndSession(Session.SessionId)) IsNot Nothing)
        AuthService.Logout(LogoutKind.UserLogout)

        ' ---------------------------------------------------------------------------------------------
        Section("8. Delete = soft delete")
        LogIn(admin)
        Check("mia logs in (an open session to be ended by the delete)", AuthService.Login("mia", "Front#Desk2026").Status = LoginStatus.Success)
        Dim miaSession As Integer = Session.SessionId
        LogIn(admin)
        UserManagementRepository.DeleteUser(miaId, "left the studio")
        Dim del As Dictionary(Of String, Object) = Row1($"SELECT is_deleted, deleted_by, deleted_at, status FROM users WHERE id = {miaId}")
        Check("the row is kept: is_deleted = 1, deleted_by = admin, deleted_at set, status Inactive",
              del IsNot Nothing AndAlso CInt(del("is_deleted")) = 1 AndAlso CInt(del("deleted_by")) = admin.Id AndAlso Not IsDBNull(del("deleted_at")) AndAlso CStr(del("status")) = "Inactive")
        Check("…its open session ended, its audit and log-in history still point at it",
              Not IsDBNull(Scalar(Of Object)($"SELECT ended_at FROM user_sessions WHERE id = {miaSession}")) AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE table_name = 'users' AND record_id = {miaId}") >= 3 AndAlso
              Scalar(Of Integer)($"SELECT COUNT(*) FROM login_history WHERE user_id = {miaId}") >= 2)
        Check("a deleted user can't log in and isn't found by the log-in lookup",
              UserRepository.GetByUsername("mia") Is Nothing AndAlso AuthService.Login("mia", "Front#Desk2026").Status = LoginStatus.InvalidCredentials)
        LogIn(admin)
        Check("its username and email stay taken",
              ExpectRefused(Sub() UserManagementRepository.AddUser(New UserInput With {.FullName = "Mia Two", .Username = "mia", .Email = "mia2@example.com", .Role = "Staff", .Status = "Active"}, tmp)) IsNot Nothing AndAlso
              ExpectRefused(Sub() UserManagementRepository.AddUser(New UserInput With {.FullName = "Mia Two", .Username = "mia2", .Email = "mia@example.com", .Role = "Staff", .Status = "Active"}, tmp)) IsNot Nothing)
        Check("a deleted account can't be edited, activated, unlocked, reset or deleted again",
              ExpectRefused(Sub() UserManagementRepository.UpdateUser(miaId, e1)) IsNot Nothing AndAlso
              ExpectRefused(Sub() UserManagementRepository.ChangeStatus(miaId, AuditService.Actions.Activate)) IsNot Nothing AndAlso
              ExpectRefused(Sub() UserManagementRepository.ResetPassword(miaId, tmp)) IsNot Nothing AndAlso
              ExpectRefused(Sub() UserManagementRepository.DeleteUser(miaId)) IsNot Nothing)
        Dim pageD As UserPageData = UserManagementRepository.LoadPage()
        Check("the list hides it from All (Total not counting it) and shows it under the Deleted filter",
              Not pageD.Users.Single(Function(u) u.Id = miaId).MatchesStatus("All statuses") AndAlso pageD.Users.Single(Function(u) u.Id = miaId).MatchesStatus(UserRules.FilterDeleted) AndAlso
              pageD.Total = pageD.Users.Count - 1)
        Check("trigger: a hard DELETE on users is refused", SqlRefused($"DELETE FROM users WHERE id = {miaId}").Contains("never deleted"))
        Check("trigger: un-deleting is refused", SqlRefused($"UPDATE users SET is_deleted = 0 WHERE id = {miaId}").Length > 0)

        ' ---------------------------------------------------------------------------------------------
        Section("9. Audit rows and the activity log viewer")
        Dim hashes As Integer = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log WHERE old_values LIKE '%$2a$%' OR new_values LIKE '%$2a$%' OR old_values LIKE '%$2b$%' OR new_values LIKE '%$2b$%' OR old_values LIKE '%password_hash%' OR new_values LIKE '%password_hash%'")
        Check("no audit row anywhere holds a password hash", hashes = 0)
        Dim tmpLeak As Integer = Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE CONCAT(COALESCE(old_values,''), COALESCE(new_values,''), COALESCE(description,'')) LIKE '%{tmp2.Replace("'", "''").Replace("%", "\%").Replace("_", "\_")}%'")
        Check("…nor a temporary password", tmpLeak = 0)
        Dim expected As String() = {"Add", "Approve", "Suspend", "Activate", "Deactivate", "Edit", "Unlock", "Reset Password", "End Session", "Delete"}
        Dim missing As List(Of String) = expected.Where(Function(a) Scalar(Of Integer)($"SELECT COUNT(*) FROM audit_log WHERE table_name = 'users' AND action = '{a}' AND username IN ('admin', 'owner2')") = 0).ToList()
        Check($"every kind of user change has an audit row on table users by the admin ({expected.Length} actions)", missing.Count = 0, String.Join(", ", missing))
        Dim found As AuditSearchResult = UserManagementRepository.SearchAudit(New AuditFilter With {.Username = "admin", .Action = "Unlock", .FromDate = Date.Today, .ToExclusive = Date.Today.AddDays(1)})
        Check("activity log search by user + action + date finds exactly the Unlock row(s)",
              found.Rows.Count = Scalar(Of Integer)("SELECT COUNT(*) FROM audit_log WHERE username = 'admin' AND action = 'Unlock' AND created_at >= CURDATE()") AndAlso
              found.Rows.Count >= 1 AndAlso found.Rows.All(Function(r) r.Action = "Unlock" AndAlso r.Username = "admin"))
        Dim byText As AuditSearchResult = UserManagementRepository.SearchAudit(New AuditFilter With {.Search = "left the studio", .FromDate = Date.Today.AddDays(-1)})
        Check("…and by text in the description", byText.Rows.Count = 1 AndAlso byText.Rows(0).Action = "Delete")
        Dim old7 As AuditSearchResult = UserManagementRepository.SearchAudit(New AuditFilter With {.Action = "Sign Up", .FromDate = Date.Today.AddDays(-7), .ToExclusive = Date.Today})
        Check("the date range is honoured (the seeded Sign Up 2 days ago is inside last week, today's rows are not)",
              old7.Rows.Count = 1 AndAlso old7.Rows(0).CreatedAt < Date.Today)
        Dim lim As AuditSearchResult = UserManagementRepository.SearchAudit(New AuditFilter With {.FromDate = Date.Today.AddDays(-400), .Limit = 3})
        Check("the result is capped and says so (Truncated)", lim.Rows.Count = 3 AndAlso lim.Truncated)
        Dim changes As List(Of AuditValueChange) = UserRules.ValueChanges("{""status"":""Active"",""is_deleted"":false}", "{""status"":""Inactive"",""is_deleted"":true,""deleted_by"":""admin""}")
        Check("old → new pairs: status Active → Inactive, is_deleted false → true, deleted_by — → admin",
              changes.Count = 3 AndAlso changes(0).OldValue = "Active" AndAlso changes(0).NewValue = "Inactive" AndAlso changes(2).OldValue = "—" AndAlso changes(2).NewValue = "admin" AndAlso changes.All(Function(c) c.Changed))
        Dim weird As New Dictionary(Of String, Object) From {{"a", "quote "" back\slash" & vbLf & "line"}, {"n", 12.5D}, {"z", Nothing}}
        Dim parsed = AuditService.ParseFlatJson(AuditService.ToJson(weird))
        Check("ParseFlatJson reads back what ToJson writes (quotes, backslash, newline, number, null)",
              parsed.Count = 3 AndAlso parsed(0).Value = CStr(weird("a")) AndAlso parsed(1).Value = "12.5" AndAlso parsed(2).Value Is Nothing)
        Dim hist As List(Of LoginEventRow) = UserManagementRepository.GetLoginHistory(New LoginHistoryFilter With {.EventType = "Failed Login", .Search = "staff2", .FromDate = Date.Today.AddDays(-2)})
        Check("login history: failed attempts for staff2 are listed (filter by event + search)",
              hist.Count >= maxFailed AndAlso hist.All(Function(h) h.EventType = "Failed Login" AndAlso h.Username.Contains("staff2")))

        ' ---------------------------------------------------------------------------------------------
        Section("10. My Account (staff)")
        Check("staff1 logs in", AuthService.Login("staff1", "Staff@123").Status = LoginStatus.Success)
        Dim mine As UserRow = AccountService.GetMyAccount()
        Check("GetMyAccount returns the caller's own row", mine.Id = staff1.Id AndAlso mine.Username = "staff1")
        Check("profile: an invalid email or another account's email is refused",
              Not AccountService.UpdateMyProfile("Liza Ramirez", "nope", "").Ok AndAlso Not AccountService.UpdateMyProfile("Liza Ramirez", "admin@example.com", "").Ok)
        Dim pr As ActionResult = AccountService.UpdateMyProfile("Liza M. Ramirez", "liza@example.com", "0917 123 0001")
        Dim me1 As Dictionary(Of String, Object) = Row1($"SELECT full_name, email, contact_no, role, username FROM users WHERE id = {staff1.Id}")
        Check("profile saved (name, email, contact); role and username unchanged; Session updated",
              pr.Ok AndAlso CStr(me1("full_name")) = "Liza M. Ramirez" AndAlso CStr(me1("email")) = "liza@example.com" AndAlso CStr(me1("role")) = "Staff" AndAlso
              CStr(me1("username")) = "staff1" AndAlso Session.CurrentUser.FullName = "Liza M. Ramirez")
        Check("audit: Edit by staff1 on users #staff1 with the changed fields only",
              CStr(LastAudit(staff1.Id)("action")) = "Edit" AndAlso CStr(LastAudit(staff1.Id)("username")) = "staff1" AndAlso
              CStr(LastAudit(staff1.Id)("new_values")).Contains("liza@example.com") AndAlso Not CStr(LastAudit(staff1.Id)("new_values")).Contains("role"))
        Dim pwBad As New List(Of String)
        If AccountService.ChangeMyPassword("Wrong#123", "Liza#Front2026", "Liza#Front2026").Ok Then pwBad.Add("wrong current")
        If AccountService.ChangeMyPassword("Staff@123", "weak", "weak").Ok Then pwBad.Add("weak")
        If AccountService.ChangeMyPassword("Staff@123", "Liza#Front2026", "Liza#Front2027").Ok Then pwBad.Add("mismatch")
        If AccountService.ChangeMyPassword("Staff@123", "Staff@123", "Staff@123").Ok Then pwBad.Add("same as current")
        Check("change password refuses: wrong current, weak (sign-up rules), mismatch, same as current", pwBad.Count = 0, String.Join(", ", pwBad))
        Dim cp As ActionResult = AccountService.ChangeMyPassword("Staff@123", "Liza#Front2026", "Liza#Front2026")
        Check("change password: saved as a BCrypt hash; audit Change Password by staff1",
              cp.Ok AndAlso BCrypt.Net.BCrypt.Verify("Liza#Front2026", Scalar(Of String)($"SELECT password_hash FROM users WHERE id = {staff1.Id}")) AndAlso
              CStr(LastAudit(staff1.Id)("action")) = "Change Password")
        AuthService.Logout(LogoutKind.UserLogout)
        Check("the new password logs in, the old one doesn't",
              AuthService.Login("staff1", "Staff@123").Status = LoginStatus.InvalidCredentials AndAlso AuthService.Login("staff1", "Liza#Front2026").Status = LoginStatus.Success)
        AuthService.Logout(LogoutKind.UserLogout)
    End Sub

#Region "Helpers"

    Private Function Clone(u As UserInput, change As Action(Of UserInput)) As UserInput
        Dim c As New UserInput With {.FullName = u.FullName, .Username = u.Username, .Email = u.Email, .ContactNo = u.ContactNo, .Role = u.Role, .Status = u.Status}
        change(c)
        Return c
    End Function

    Private Function UsersFingerprint() As String
        Return String.Join("|", Rows("SELECT id, full_name, username, email, role, status, is_locked, failed_login_attempts, is_deleted, must_change_password, password_hash FROM users ORDER BY id").
                           Select(Function(d) String.Join(",", d.Values.Select(Function(v) Convert.ToString(v)))))
    End Function

    Private Function LastAudit(recordId As Integer) As Dictionary(Of String, Object)
        Return Row1($"SELECT action, username, COALESCE(old_values, '') AS old_values, COALESCE(new_values, '') AS new_values, COALESCE(description, '') AS description " &
                    $"FROM audit_log WHERE table_name = 'users' AND record_id = {recordId} ORDER BY id DESC LIMIT 1")
    End Function

    ''' <summary>Runs SQL that a trigger should refuse; returns the refusal message ("" when it was NOT refused).</summary>
    Private Function SqlRefused(sql As String) As String
        Try
            Exec(sql)
            Return ""
        Catch ex As MySqlException When ex.Number = 1644
            Return ex.Message
        End Try
    End Function

    Private Sub LogIn(u As User)
        GetType(Session).GetMethod("Start", BindingFlags.Static Or BindingFlags.NonPublic).Invoke(Nothing, New Object() {u, 0})
        Console.WriteLine($"   (acting as {u.Username}, {u.Role})")
    End Sub

    Private Sub Session_Clear()
        GetType(Session).GetMethod("Clear", BindingFlags.Static Or BindingFlags.NonPublic).Invoke(Nothing, Nothing)
    End Sub

    Private Sub Section(title As String)
        Console.WriteLine()
        Console.WriteLine(title)
    End Sub

    Private Sub Check(name As String, ok As Boolean, Optional detail As String = Nothing)
        If ok Then
            _passed += 1
            Console.WriteLine("   PASS  " & name)
        Else
            Fail(name, detail)
        End If
    End Sub

    Private Sub Fail(name As String, detail As String)
        _failed += 1
        Console.WriteLine("   FAIL  " & name & If(String.IsNullOrEmpty(detail), "", "  [" & detail & "]"))
    End Sub

    Private Function ExpectRefused(work As Action) As String
        Try
            work()
            Return Nothing
        Catch ex As ActionRefusedException
            Return ex.Message
        End Try
    End Function

    Private Function Scalar(Of T)(sql As String) As T
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Dim v As Object = cmd.ExecuteScalar()
                If v Is Nothing OrElse IsDBNull(v) Then Return Nothing
                If GetType(T) Is GetType(Object) Then Return CType(v, T)
                Return CType(Convert.ChangeType(v, GetType(T)), T)
            End Using
        End Using
    End Function

    Private Sub Exec(sql As String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Function Rows(sql As String) As List(Of Dictionary(Of String, Object))
        Dim list As New List(Of Dictionary(Of String, Object))
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        Dim d As New Dictionary(Of String, Object)
                        For i As Integer = 0 To r.FieldCount - 1
                            Dim v As Object = r.GetValue(i)
                            ' TINYINT(1) comes back as Boolean; CInt(True) is -1 in VB, so keep flags as 0 / 1.
                            If TypeOf v Is Boolean Then v = If(CBool(v), 1, 0)
                            d(r.GetName(i)) = v
                        Next
                        list.Add(d)
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    Private Function Row1(sql As String) As Dictionary(Of String, Object)
        Return Rows(sql).FirstOrDefault()
    End Function

#End Region

End Module
