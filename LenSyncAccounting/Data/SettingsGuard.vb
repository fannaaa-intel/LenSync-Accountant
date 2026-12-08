Imports MySql.Data.MySqlClient

''' <summary>
''' The administrator checks every Settings repository call makes (same rule as User Management): first against
''' this PC's Session, then, inside the call's transaction, against the users table (still an active, not deleted
''' administrator). Refusals are SettingsActionException (an ActionRefusedException) with a message for the user.
''' </summary>
Friend NotInheritable Class SettingsGuard

    Private Sub New()
    End Sub

    Public Const AdminOnlyMessage As String = "Settings are for the studio's administrator (owner) only."

    Public Shared Sub RequireAdmin(what As String)
        If Not Session.IsLoggedIn Then Throw New SettingsActionException("You are not logged in.")
        If Not Session.IsAdmin Then
            AppLog.Warn($"{Session.CurrentUser.Username} was refused: {what}; administrators only.")
            Throw New SettingsActionException(AdminOnlyMessage)
        End If
    End Sub

    Public Shared Sub RequireAdminInDb(conn As MySqlConnection, tx As MySqlTransaction)
        Using cmd As New MySqlCommand("SELECT role = 'Administrator' AND status = 'Active' AND is_deleted = 0 FROM users WHERE id = @me", conn, tx)
            cmd.Parameters.AddWithValue("@me", Session.CurrentUser.Id)
            Dim v As Object = cmd.ExecuteScalar()
            If v Is Nothing OrElse IsDBNull(v) OrElse Convert.ToInt32(v) <> 1 Then
                AppLog.Warn($"{Session.CurrentUser.Username} is no longer an active administrator in the database; refused.")
                Throw New SettingsActionException("Your account is no longer an active administrator. Log out and log in again.")
            End If
        End Using
    End Sub

    ''' <summary>Both checks on a fresh connection (for read-only calls that don't open a transaction).</summary>
    Public Shared Sub RequireAdminNow(what As String)
        RequireAdmin(what)
        Using conn = Db.GetConnection()
            RequireAdminInDb(conn, Nothing)
        End Using
    End Sub

End Class
