Imports System.Security.Cryptography
Imports MySql.Data.MySqlClient

''' <summary>Login events (login_history), sessions (user_sessions) and reset codes (password_resets).</summary>
Public NotInheritable Class SecurityRepository

    Private Sub New()
    End Sub

    ''' <summary>login_history.event_type values (match the CHECK constraint).</summary>
    Public NotInheritable Class LoginEvents
        Private Sub New()
        End Sub
        Public Const Login As String = "Login"
        Public Const Logout As String = "Logout"
        Public Const FailedLogin As String = "Failed Login"
        Public Const Locked As String = "Locked"
        Public Const Blocked As String = "Blocked"
        ''' <summary>Old rows only: automatic logout was removed in Phase 11.2.</summary>
        Public Const AutoLogout As String = "Auto Logout"
        Public Const SessionEnded As String = "Session Ended"
    End Class

    ''' <summary>user_sessions.end_reason values (match the CHECK constraint).</summary>
    Public NotInheritable Class SessionEndReasons
        Private Sub New()
        End Sub
        Public Const Logout As String = "Logout"
        ''' <summary>Old rows only: automatic logout was removed in Phase 11.2.</summary>
        Public Const AutoLogout As String = "Auto Logout"
        Public Const EndedByAdmin As String = "Ended by Admin"
        Public Const AppClosed As String = "App Closed"
    End Class

    Private Shared ReadOnly Property Machine As String
        Get
            Return Truncate(Environment.MachineName, 100)
        End Get
    End Property

#Region "login_history"

    ''' <summary>One row per login, logout, failed or blocked attempt. userId is Nothing for unknown usernames.</summary>
    Public Shared Sub AddLoginEvent(userId As Integer?, username As String, eventType As String,
                                    Optional sessionId As Integer? = Nothing, Optional details As String = Nothing)
        Const sql As String =
            "INSERT INTO login_history (user_id, username, event_type, session_id, machine_name, details) " &
            "VALUES (@uid, @u, @ev, @sid, @m, @d)"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@uid", If(userId.HasValue, CObj(userId.Value), DBNull.Value))
                cmd.Parameters.AddWithValue("@u", Truncate(If(username, ""), 50))
                cmd.Parameters.AddWithValue("@ev", eventType)
                cmd.Parameters.AddWithValue("@sid", If(sessionId.HasValue, CObj(sessionId.Value), DBNull.Value))
                cmd.Parameters.AddWithValue("@m", Machine)
                cmd.Parameters.AddWithValue("@d", If(details Is Nothing, DBNull.Value, CObj(Truncate(details, 255))))
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

#End Region

#Region "user_sessions"

    ''' <summary>Opens a session row with a random token. Returns its id.</summary>
    Public Shared Function StartSession(userId As Integer) As Integer
        Dim tokenBytes(31) As Byte
        Using rng = RandomNumberGenerator.Create()
            rng.GetBytes(tokenBytes)
        End Using
        Dim token As String = BitConverter.ToString(tokenBytes).Replace("-", "").ToLowerInvariant()

        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(
                "INSERT INTO user_sessions (user_id, session_token, machine_name) VALUES (@uid, @t, @m)", conn)
                cmd.Parameters.AddWithValue("@uid", userId)
                cmd.Parameters.AddWithValue("@t", token)
                cmd.Parameters.AddWithValue("@m", Machine)
                cmd.ExecuteNonQuery()
                Return CInt(cmd.LastInsertedId)
            End Using
        End Using
    End Function

    ''' <summary>Closes the session if it is still open. Returns False when it had already ended.</summary>
    Public Shared Function EndSession(sessionId As Integer, reason As String) As Boolean
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(
                "UPDATE user_sessions SET ended_at = NOW(), end_reason = @r WHERE id = @id AND ended_at IS NULL", conn)
                cmd.Parameters.AddWithValue("@r", reason)
                cmd.Parameters.AddWithValue("@id", sessionId)
                Return cmd.ExecuteNonQuery() > 0
            End Using
        End Using
    End Function

    Public Shared Sub TouchSession(sessionId As Integer)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("UPDATE user_sessions SET last_activity_at = NOW() WHERE id = @id AND ended_at IS NULL", conn)
                cmd.Parameters.AddWithValue("@id", sessionId)
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    ''' <summary>
    ''' The session watcher's check (frmMain, every 30 s): stamps last_activity_at and reads whether the session was
    ''' ended (e.g. by an administrator) and the account's status / role / deleted flag now.
    ''' </summary>
    Public Shared Function CheckSession(sessionId As Integer) As SessionState
        Const sql As String =
            "SELECT s.ended_at, COALESCE(s.end_reason, '') AS end_reason, u.status, u.role, u.is_deleted " &
            "FROM user_sessions s JOIN users u ON u.id = s.user_id WHERE s.id = @id"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("UPDATE user_sessions SET last_activity_at = NOW() WHERE id = @id AND ended_at IS NULL", conn)
                cmd.Parameters.AddWithValue("@id", sessionId)
                cmd.ExecuteNonQuery()
            End Using
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@id", sessionId)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return New SessionState()
                    Return New SessionState With {
                        .Exists = True,
                        .Ended = Not r.IsDBNull(0),
                        .EndReason = r.GetString("end_reason"),
                        .UserStatus = r.GetString("status"),
                        .UserRole = r.GetString("role"),
                        .UserDeleted = r.GetBoolean("is_deleted")}
                End Using
            End Using
        End Using
    End Function

#End Region

#Region "password_resets"

    ''' <summary>The newest reset request of a user. Older requests are ignored, so a new code cancels earlier ones.</summary>
    Public Shared Function GetLatestReset(userId As Integer) As PasswordResetRow
        Const sql As String =
            "SELECT id, otp_hash, requested_at, expires_at, verified_at, used_at, attempts, NOW() AS db_now " &
            "FROM password_resets WHERE user_id = @uid ORDER BY id DESC LIMIT 1"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@uid", userId)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return Nothing
                    Return New PasswordResetRow With {
                        .Id = r.GetInt32("id"),
                        .OtpHash = r.GetString("otp_hash"),
                        .RequestedAt = r.GetDateTime("requested_at"),
                        .ExpiresAt = r.GetDateTime("expires_at"),
                        .VerifiedAt = If(r.IsDBNull(r.GetOrdinal("verified_at")), CType(Nothing, DateTime?), r.GetDateTime("verified_at")),
                        .UsedAt = If(r.IsDBNull(r.GetOrdinal("used_at")), CType(Nothing, DateTime?), r.GetDateTime("used_at")),
                        .Attempts = r.GetInt32("attempts"),
                        .DbNow = r.GetDateTime("db_now")
                    }
                End Using
            End Using
        End Using
    End Function

    ''' <summary>Stores a new hashed code. Expiry is computed by the database clock. Returns (id, expires_at).</summary>
    Public Shared Function InsertReset(userId As Integer, otpHash As String, sentTo As String, expiryMinutes As Integer) As (Id As Integer, ExpiresAt As DateTime)
        Using conn = Db.GetConnection()
            Dim newId As Integer
            Using cmd As New MySqlCommand(
                "INSERT INTO password_resets (user_id, otp_hash, sent_to_email, requested_at, expires_at, machine_name) " &
                "VALUES (@uid, @h, @e, NOW(), NOW() + INTERVAL @min MINUTE, @m)", conn)
                cmd.Parameters.AddWithValue("@uid", userId)
                cmd.Parameters.AddWithValue("@h", otpHash)
                cmd.Parameters.AddWithValue("@e", sentTo)
                cmd.Parameters.AddWithValue("@min", expiryMinutes)
                cmd.Parameters.AddWithValue("@m", Machine)
                cmd.ExecuteNonQuery()
                newId = CInt(cmd.LastInsertedId)
            End Using
            Using cmd As New MySqlCommand("SELECT expires_at FROM password_resets WHERE id = @id", conn)
                cmd.Parameters.AddWithValue("@id", newId)
                Return (newId, Convert.ToDateTime(cmd.ExecuteScalar()))
            End Using
        End Using
    End Function

    Public Shared Sub AddResetAttempt(resetId As Integer)
        ExecuteReset("UPDATE password_resets SET attempts = attempts + 1 WHERE id = @id", resetId)
    End Sub

    Public Shared Sub MarkResetVerified(resetId As Integer)
        ExecuteReset("UPDATE password_resets SET verified_at = NOW() WHERE id = @id AND verified_at IS NULL", resetId)
    End Sub

    Public Shared Sub MarkResetUsed(resetId As Integer)
        ExecuteReset("UPDATE password_resets SET used_at = NOW() WHERE id = @id", resetId)
    End Sub

    Private Shared Sub ExecuteReset(sql As String, resetId As Integer)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@id", resetId)
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

#End Region

    Private Shared Function Truncate(text As String, length As Integer) As String
        If text Is Nothing Then Return ""
        Return If(text.Length <= length, text, text.Substring(0, length))
    End Function

End Class

''' <summary>A password_resets row. DbNow is the database clock when it was read (compare times with it).</summary>
Public Class PasswordResetRow
    Public Property Id As Integer
    Public Property OtpHash As String = ""
    Public Property RequestedAt As DateTime
    Public Property ExpiresAt As DateTime
    Public Property VerifiedAt As DateTime?
    Public Property UsedAt As DateTime?
    Public Property Attempts As Integer
    Public Property DbNow As DateTime
End Class
