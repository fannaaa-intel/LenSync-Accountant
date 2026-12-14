Imports System.IO
Imports System.Reflection
Imports System.Text
Imports System.Text.RegularExpressions
Imports MySql.Data.MySqlClient

''' <summary>
''' The database migrations this version of LenSync can apply after restoring an older backup. The files in
''' database\migrations are embedded in the exe, so an installed copy has them too.
'''
''' Only 005 and later: the backup feature came with migration 004, so every backup already has 001-004.
''' There is no version table; like database/README.md, each migration is recognised by something it creates.
'''
''' New migration: embed its file in LenSyncAccounting.vbproj and add it to All (Phase11Tests checks both).
''' </summary>
Public NotInheritable Class SchemaMigrations

    Private Sub New()
    End Sub

    ''' <summary>One migration file and the query (0 / 1, @db = database name) that tells whether a database has it.</summary>
    Public NotInheritable Class Migration
        Public ReadOnly Property Number As Integer
        Public ReadOnly Property FileName As String
        Friend ReadOnly Property Probe As String

        Friend Sub New(number As Integer, fileName As String, probe As String)
            Me.Number = number
            Me.FileName = fileName
            Me.Probe = probe
        End Sub
    End Class

    Private Const ColumnProbe As String = "SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = @db AND "

    ''' <summary>In the order they must run.</summary>
    Public Shared ReadOnly Property All As IReadOnlyList(Of Migration) = New List(Of Migration) From {
        New Migration(5, "005_approval_workflow.sql", ColumnProbe & "table_name = 'expense_transactions' AND column_name = 'is_rejected'"),
        New Migration(6, "006_salaries_and_auto_logout.sql", ColumnProbe & "table_name = 'studio_settings' AND column_name = 'auto_logout_minutes' AND column_default = '0'"),
        New Migration(7, "007_credit_terms.sql", ColumnProbe & "table_name = 'revenue_transactions' AND column_name = 'credit_terms_days'")}

    ''' <summary>What every backup has (migration 004).</summary>
    Private Const BaseProbe As String = ColumnProbe & "table_name = 'accounting_periods' AND column_name = 'reopen_reason'"

    ''' <summary>The schema version this LenSync works with: the number of its newest migration.</summary>
    Public Shared ReadOnly Property Latest As Integer
        Get
            Return All(All.Count - 1).Number
        End Get
    End Property

    ''' <summary>The migrations a database doesn't have yet, in order. Refuses one from before migration 004.</summary>
    Public Shared Function Missing(conn As MySqlConnection, dbName As String) As List(Of Migration)
        If Not Has(conn, dbName, BaseProbe) Then
            Throw New SettingsActionException("Its database is older than LenSync can update (before migration 004).")
        End If
        Return All.Where(Function(m) Not Has(conn, dbName, m.Probe)).ToList()
    End Function

    ''' <summary>The last migration a database has without a gap before it (written in the backup's manifest).</summary>
    Public Shared Function Version(conn As MySqlConnection, dbName As String) As Integer
        Dim n As Integer = All(0).Number - 1
        For Each m In All
            If Not Has(conn, dbName, m.Probe) Then Exit For
            n = m.Number
        Next
        Return n
    End Function

    Private Shared Function Has(conn As MySqlConnection, dbName As String, probe As String) As Boolean
        Using cmd As New MySqlCommand(probe, conn)
            cmd.Parameters.AddWithValue("@db", dbName)
            Return Convert.ToInt32(cmd.ExecuteScalar()) > 0
        End Using
    End Function

    ''' <summary>
    ''' The migration's SQL for mysql.exe, without its USE line: the files name lensync_accounting_db, but a restore must
    ''' only ever change the database being restored. Refuses a script that still names that database.
    ''' </summary>
    Public Shared Function Script(m As Migration) As String
        Dim text As String
        Using s As Stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LenSyncAccounting.Migrations." & m.FileName)
            If s Is Nothing Then Throw New SettingsActionException($"The migration {m.FileName} is missing from this copy of LenSync.")
            Using r As New StreamReader(s, Encoding.UTF8)
                text = r.ReadToEnd()
            End Using
        End Using
        text = Regex.Replace(text, "^[ \t]*USE[ \t]+[^;\r\n]+;[ \t]*\r?$", "", RegexOptions.Multiline Or RegexOptions.IgnoreCase)
        If text.IndexOf("lensync_accounting_db", StringComparison.OrdinalIgnoreCase) >= 0 Then
            Throw New SettingsActionException($"The migration {m.FileName} names a database and can't be used for a restore.")
        End If
        Return text
    End Function

End Class
