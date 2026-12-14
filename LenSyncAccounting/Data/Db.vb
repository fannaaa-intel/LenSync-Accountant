Imports System.Configuration
Imports MySql.Data.MySqlClient

''' <summary>
''' Single entry point for database connections. The connection string comes from App.config
''' (name "LenSyncAccountingDb"), never from code.
''' Usage:  Using conn = Db.GetConnection() ... End Using   (the connection is already open)
''' </summary>
Public NotInheritable Class Db

    Private Sub New()
    End Sub

    Public Const ConnectionName As String = "LenSyncAccountingDb"

    ''' <summary>The configured connection string. Throws a clear error if App.config lacks it.</summary>
    Public Shared ReadOnly Property ConnectionString As String
        Get
            Dim entry As ConnectionStringSettings = ConfigurationManager.ConnectionStrings(ConnectionName)
            If entry Is Nothing OrElse String.IsNullOrWhiteSpace(entry.ConnectionString) Then
                Throw New ConfigurationErrorsException(
                    $"The connection string ""{ConnectionName}"" is missing from LenSyncAccounting.exe.config.")
            End If
            Return entry.ConnectionString
        End Get
    End Property

    ''' <summary>Database name from the connection string (lensync_accounting_db on dev).</summary>
    Public Shared ReadOnly Property DatabaseName As String
        Get
            Return New MySqlConnectionStringBuilder(ConnectionString).Database
        End Get
    End Property

    ''' <summary>"root@localhost:3306", for status screens. Never includes the password.</summary>
    Public Shared ReadOnly Property ServerDisplay As String
        Get
            Dim csb As New MySqlConnectionStringBuilder(ConnectionString)
            Return $"{csb.UserID}@{csb.Server}:{csb.Port}"
        End Get
    End Property

    ''' <summary>
    ''' Returns an OPEN connection to the LenSync database. Always wrap it in Using.
    ''' </summary>
    Public Shared Function GetConnection() As MySqlConnection
        Dim conn As New MySqlConnection(ConnectionString)
        Try
            conn.Open()
            Return conn
        Catch
            conn.Dispose()
            Throw
        End Try
    End Function

    ''' <summary>
    ''' Checks the server and the database separately, so the message can say exactly what is wrong
    ''' (MySQL not started, wrong password, database not created yet...). Never throws.
    ''' </summary>
    Public Shared Function TestConnection() As DbTestResult
        Dim result As New DbTestResult()
        Try
            Dim csb As New MySqlConnectionStringBuilder(ConnectionString)
            result.DatabaseName = csb.Database
            result.ServerDisplay = $"{csb.UserID}@{csb.Server}:{csb.Port}"

            ' 1) Server only (no database), so a missing database doesn't look like a dead server.
            Dim serverOnly As New MySqlConnectionStringBuilder(csb.ConnectionString) With {.Database = ""}
            Using conn As New MySqlConnection(serverOnly.ConnectionString)
                conn.Open()
                result.ServerReachable = True
                result.ServerVersion = CleanVersion(conn.ServerVersion)

                Using cmd As New MySqlCommand(
                    "SELECT COUNT(*) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = @name", conn)
                    cmd.Parameters.AddWithValue("@name", csb.Database)
                    result.DatabaseExists = Convert.ToInt32(cmd.ExecuteScalar()) > 0
                End Using
            End Using

            ' 2) The real connection the app will use.
            If result.DatabaseExists Then
                Using conn As MySqlConnection = GetConnection()
                    Using cmd As New MySqlCommand("SELECT 1", conn)
                        cmd.ExecuteScalar()
                    End Using
                End Using
                result.Message = $"Connected to {result.ServerVersion} and opened ""{result.DatabaseName}""."
            Else
                result.Message = $"MySQL is running, but the database ""{result.DatabaseName}"" does not exist yet. " &
                                 "Import schema.sql, then seed.sql, from the newest folder in database\full_install."
            End If

        Catch ex As MySqlException
            result.Message = FriendlyMessage(ex)
            result.TechnicalDetail = ex.Message
        Catch ex As Exception
            result.Message = "Could not read the database settings: " & ex.Message
            result.TechnicalDetail = ex.ToString()
        End Try
        Return result
    End Function

    ''' <summary>Plain-language text for the MySQL errors a studio user is likely to hit.</summary>
    Public Shared Function FriendlyMessage(ex As MySqlException) As String
        Dim code As Integer = ex.Number
        Dim inner As MySqlException = TryCast(ex.InnerException, MySqlException)
        If inner IsNot Nothing AndAlso inner.Number <> 0 Then code = inner.Number

        Select Case code
            Case 1042, 2002, 2003
                Return "Cannot reach the MySQL server. Open the XAMPP Control Panel and click Start next to MySQL, then try again."
            Case 1045
                Return "MySQL refused the user name or password in LenSyncAccounting.exe.config."
            Case 1049
                Return "The LenSync database does not exist yet. In phpMyAdmin, import schema.sql, then seed.sql, from the newest folder in database\full_install."
            Case 1044
                Return "The MySQL user has no access to the LenSync database."
            Case 1644
                ' Raised by the database's own rules (schema.sql triggers: closed periods,
                ' posted journal entries, no hard deletes...). Their text is written for users.
                Return ex.Message
            Case Else
                If ex.Message.IndexOf("Unable to connect", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    Return "Cannot reach the MySQL server. Open the XAMPP Control Panel and click Start next to MySQL, then try again."
                End If
                Return "Database error: " & ex.Message
        End Select
    End Function

    ''' <summary>"5.5.5-10.4.32-MariaDB" → "MariaDB 10.4.32"; "8.0.36" → "MySQL 8.0.36".</summary>
    Private Shared Function CleanVersion(raw As String) As String
        If String.IsNullOrEmpty(raw) Then Return "MySQL"
        Dim v As String = raw
        If v.StartsWith("5.5.5-", StringComparison.Ordinal) Then v = v.Substring(6)
        Dim idx As Integer = v.IndexOf("-MariaDB", StringComparison.OrdinalIgnoreCase)
        If idx >= 0 Then Return "MariaDB " & v.Substring(0, idx)
        Return "MySQL " & v
    End Function

End Class

''' <summary>Outcome of Db.TestConnection().</summary>
Public Class DbTestResult
    Public Property ServerReachable As Boolean
    Public Property DatabaseExists As Boolean
    Public Property ServerVersion As String = ""
    Public Property DatabaseName As String = ""
    Public Property ServerDisplay As String = ""
    Public Property Message As String = ""
    Public Property TechnicalDetail As String = ""

    ''' <summary>True when the app can use the database right now.</summary>
    Public ReadOnly Property Success As Boolean
        Get
            Return ServerReachable AndAlso DatabaseExists
        End Get
    End Property
End Class
