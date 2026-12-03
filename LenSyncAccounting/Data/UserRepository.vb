Imports MySql.Data.MySqlClient

''' <summary>
''' Reads and writes the users table. Soft-deleted users (is_deleted = 1) are never returned:
''' they can't log in, sign up again under the same name, or reset a password.
''' </summary>
Public NotInheritable Class UserRepository

    Private Sub New()
    End Sub

    Private Const SelectColumns As String =
        "SELECT id, full_name, username, email, contact_no, password_hash, role, status, is_locked, " &
        "failed_login_attempts, last_login_at, must_change_password FROM users "

    Public Shared Function GetById(id As Integer) As User
        Return QuerySingle(SelectColumns & "WHERE id = @id AND is_deleted = 0", New MySqlParameter("@id", id))
    End Function

    Public Shared Function GetByUsername(username As String) As User
        Return QuerySingle(SelectColumns & "WHERE username = @u AND is_deleted = 0", New MySqlParameter("@u", username))
    End Function

    ''' <summary>Forgot password: the user whose username OR email matches.</summary>
    Public Shared Function FindByUsernameOrEmail(text As String) As User
        Return QuerySingle(SelectColumns & "WHERE (username = @t OR email = @t) AND is_deleted = 0 ORDER BY username = @t DESC LIMIT 1",
                           New MySqlParameter("@t", text))
    End Function

    ''' <summary>Includes soft-deleted users: the unique key still holds their name.</summary>
    Public Shared Function UsernameExists(username As String) As Boolean
        Return ExistsWhere("username = @v", username)
    End Function

    ''' <summary>Includes soft-deleted users: the unique key still holds their email.</summary>
    Public Shared Function EmailExists(email As String) As Boolean
        Return ExistsWhere("email = @v", email)
    End Function

    ''' <summary>New self-registered account (status Pending, role Staff). Returns the new id.</summary>
    Public Shared Function InsertSignUp(fullName As String, username As String, email As String, passwordHash As String) As Integer
        Const sql As String =
            "INSERT INTO users (full_name, username, email, password_hash, role, status, must_change_password, " &
            "password_changed_at, terms_accepted_at, created_by) " &
            "VALUES (@name, @u, @e, @h, @role, @status, 0, NOW(), NOW(), NULL)"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@name", fullName)
                cmd.Parameters.AddWithValue("@u", username)
                cmd.Parameters.AddWithValue("@e", email)
                cmd.Parameters.AddWithValue("@h", passwordHash)
                cmd.Parameters.AddWithValue("@role", UserRoles.Staff)
                cmd.Parameters.AddWithValue("@status", UserStatuses.Pending)
                cmd.ExecuteNonQuery()
                Return CInt(cmd.LastInsertedId)
            End Using
        End Using
    End Function

    ''' <summary>
    ''' Counts one wrong password and locks the account when it reaches maxFailed.
    ''' Returns the new count, whether the account is now locked, and whether THIS attempt locked it.
    ''' </summary>
    Public Shared Function RegisterFailedLogin(id As Integer, maxFailed As Integer) As (Failed As Integer, Locked As Boolean, JustLocked As Boolean)
        ' MySQL evaluates single-table SET assignments left to right, so the lock columns are set
        ' BEFORE failed_login_attempts changes and all three see the old count.
        Const updateSql As String =
            "UPDATE users SET " &
            "  locked_at = IF(is_locked = 0 AND failed_login_attempts + 1 >= @max, NOW(), locked_at), " &
            "  is_locked = IF(failed_login_attempts + 1 >= @max, 1, is_locked), " &
            "  failed_login_attempts = failed_login_attempts + 1 " &
            "WHERE id = @id"
        Using conn = Db.GetConnection()
            Dim wasLocked As Boolean
            Using cmd As New MySqlCommand("SELECT is_locked FROM users WHERE id = @id", conn)
                cmd.Parameters.AddWithValue("@id", id)
                wasLocked = Convert.ToBoolean(cmd.ExecuteScalar())
            End Using
            Using cmd As New MySqlCommand(updateSql, conn)
                cmd.Parameters.AddWithValue("@id", id)
                cmd.Parameters.AddWithValue("@max", maxFailed)
                cmd.ExecuteNonQuery()
            End Using
            Using cmd As New MySqlCommand("SELECT failed_login_attempts, is_locked FROM users WHERE id = @id", conn)
                cmd.Parameters.AddWithValue("@id", id)
                Using r = cmd.ExecuteReader()
                    r.Read()
                    Dim failed As Integer = r.GetInt32(0)
                    Dim locked As Boolean = r.GetBoolean(1)
                    Return (failed, locked, locked AndAlso Not wasLocked)
                End Using
            End Using
        End Using
    End Function

    ''' <summary>Right password: clear the failed-attempt counter (and stamp last_login_at for a real login).</summary>
    Public Shared Sub RegisterCorrectPassword(id As Integer, stampLastLogin As Boolean)
        Dim sql As String = "UPDATE users SET failed_login_attempts = 0" &
                            If(stampLastLogin, ", last_login_at = NOW()", "") & " WHERE id = @id"
        Execute(sql, New MySqlParameter("@id", id))
    End Sub

    ''' <summary>
    ''' Saves a new password hash and clears must_change_password. unlock = True also clears the lock
    ''' (used by the emailed-code reset, which proves the user owns the account).
    ''' </summary>
    Public Shared Sub UpdatePassword(id As Integer, passwordHash As String, unlock As Boolean)
        Dim sql As String =
            "UPDATE users SET password_hash = @h, must_change_password = 0, password_changed_at = NOW()" &
            If(unlock, ", is_locked = 0, locked_at = NULL, failed_login_attempts = 0", "") &
            " WHERE id = @id"
        Execute(sql, New MySqlParameter("@h", passwordHash), New MySqlParameter("@id", id))
    End Sub

#Region "Helpers"

    Private Shared Function QuerySingle(sql As String, ParamArray parameters As MySqlParameter()) As User
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddRange(parameters)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return Nothing
                    Return Map(r)
                End Using
            End Using
        End Using
    End Function

    Private Shared Function ExistsWhere(condition As String, value As String) As Boolean
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT EXISTS(SELECT 1 FROM users WHERE " & condition & ")", conn)
                cmd.Parameters.AddWithValue("@v", value)
                Return Convert.ToInt32(cmd.ExecuteScalar()) = 1
            End Using
        End Using
    End Function

    Private Shared Sub Execute(sql As String, ParamArray parameters As MySqlParameter())
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddRange(parameters)
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Shared Function Map(r As MySqlDataReader) As User
        Return New User With {
            .Id = r.GetInt32("id"),
            .FullName = r.GetString("full_name"),
            .Username = r.GetString("username"),
            .Email = r.GetString("email"),
            .ContactNo = If(r.IsDBNull(r.GetOrdinal("contact_no")), Nothing, r.GetString("contact_no")),
            .PasswordHash = r.GetString("password_hash"),
            .Role = r.GetString("role"),
            .Status = r.GetString("status"),
            .IsLocked = r.GetBoolean("is_locked"),
            .FailedLoginAttempts = r.GetInt32("failed_login_attempts"),
            .LastLoginAt = If(r.IsDBNull(r.GetOrdinal("last_login_at")), CType(Nothing, DateTime?), r.GetDateTime("last_login_at")),
            .MustChangePassword = r.GetBoolean("must_change_password")
        }
    End Function

#End Region

End Class
