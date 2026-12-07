Imports System.Globalization
Imports System.Text
Imports MySql.Data.MySqlClient

''' <summary>
''' Writes audit_log rows: who did what to which record, with old → new values as JSON.
''' Never put password hashes or reset codes in the values.
''' </summary>
Public NotInheritable Class AuditService

    Private Sub New()
    End Sub

    ''' <summary>audit_log.action values used so far.</summary>
    Public NotInheritable Class Actions
        Private Sub New()
        End Sub
        Public Const Add As String = "Add"
        Public Const Edit As String = "Edit"
        Public Const SignUp As String = "Sign Up"
        Public Const ChangePassword As String = "Change Password"
        Public Const ResetPassword As String = "Reset Password"
        Public Const Lock As String = "Lock"
        Public Const Import As String = "Import"
        Public Const Verify As String = "Verify"
        Public Const FlagDuplicate As String = "Flag Duplicate"
        Public Const UnflagDuplicate As String = "Unflag Duplicate"
        Public Const Delete As String = "Delete"
        Public Const Adjust As String = "Adjust"
        Public Const Post As String = "Post"
        Public Const Reverse As String = "Reverse"
        Public Const Void As String = "Void"
        ''' <summary>A Financial Report was generated (and saved to report_history).</summary>
        Public Const Generate As String = "Generate"
        ''' <summary>A saved report was opened from View Report History.</summary>
        Public Const View As String = "View"
        ''' <summary>A payment was recorded against a bill (Phase 7.5).</summary>
        Public Const RecordPayment As String = "Record Payment"
        ''' <summary>An expense was turned into a fixed asset.</summary>
        Public Const Capitalise As String = "Capitalise"
        ''' <summary>A fixed asset was disposed of (no more depreciation).</summary>
        Public Const Dispose As String = "Dispose"
        ''' <summary>A depreciation run (Draft journal entry) was created for a month.</summary>
        Public Const Depreciate As String = "Depreciate"
    End Class

    ''' <summary>
    ''' Adds one audit row. actorId / actorName default to the logged-in user; pass them for actions
    ''' done before anyone is logged in (sign-up, forgot password), where the actor is the account itself.
    ''' </summary>
    Public Shared Sub Log(action As String, tableName As String, recordId As Long?,
                          oldValues As IDictionary(Of String, Object), newValues As IDictionary(Of String, Object),
                          description As String,
                          Optional actorId As Integer? = Nothing, Optional actorName As String = Nothing)
        If Not actorId.HasValue AndAlso Session.IsLoggedIn Then actorId = Session.CurrentUser.Id
        If actorName Is Nothing AndAlso Session.IsLoggedIn Then actorName = Session.CurrentUser.Username

        Using conn = Db.GetConnection()
            Log(conn, Nothing, action, tableName, recordId, oldValues, newValues, description, actorId, actorName)
        End Using
    End Sub

    ''' <summary>
    ''' Same as Log, on the caller's connection and transaction, so the change and its audit row are
    ''' committed (or rolled back) together. tx may be Nothing.
    ''' </summary>
    Public Shared Sub Log(conn As MySqlConnection, tx As MySqlTransaction, action As String, tableName As String, recordId As Long?,
                          oldValues As IDictionary(Of String, Object), newValues As IDictionary(Of String, Object),
                          description As String,
                          Optional actorId As Integer? = Nothing, Optional actorName As String = Nothing)
        If Not actorId.HasValue AndAlso Session.IsLoggedIn Then actorId = Session.CurrentUser.Id
        If actorName Is Nothing AndAlso Session.IsLoggedIn Then actorName = Session.CurrentUser.Username

        Const sql As String =
            "INSERT INTO audit_log (user_id, username, action, table_name, record_id, old_values, new_values, description, machine_name) " &
            "VALUES (@uid, @u, @a, @t, @rid, @old, @new, @d, @m)"
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@uid", If(actorId.HasValue, CObj(actorId.Value), DBNull.Value))
            cmd.Parameters.AddWithValue("@u", If(actorName Is Nothing, DBNull.Value, CObj(actorName)))
            cmd.Parameters.AddWithValue("@a", action)
            cmd.Parameters.AddWithValue("@t", If(tableName Is Nothing, DBNull.Value, CObj(tableName)))
            cmd.Parameters.AddWithValue("@rid", If(recordId.HasValue, CObj(recordId.Value), DBNull.Value))
            cmd.Parameters.AddWithValue("@old", If(oldValues Is Nothing, DBNull.Value, CObj(ToJson(oldValues))))
            cmd.Parameters.AddWithValue("@new", If(newValues Is Nothing, DBNull.Value, CObj(ToJson(newValues))))
            cmd.Parameters.AddWithValue("@d", If(description Is Nothing, DBNull.Value, CObj(Truncate(description, 500))))
            cmd.Parameters.AddWithValue("@m", Truncate(Environment.MachineName, 100))
            cmd.ExecuteNonQuery()
        End Using
    End Sub

    ''' <summary>Every audit_log row about one record, oldest first (History).</summary>
    Public Shared Function GetHistory(tableName As String, recordId As Long) As List(Of AuditEntry)
        Const sql As String =
            "SELECT id, created_at, COALESCE(username, '') AS username, action, COALESCE(description, '') AS description, " &
            "       COALESCE(old_values, '') AS old_values, COALESCE(new_values, '') AS new_values " &
            "FROM audit_log WHERE table_name = @t AND record_id = @rid ORDER BY created_at, id"
        Dim list As New List(Of AuditEntry)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@t", tableName)
                cmd.Parameters.AddWithValue("@rid", recordId)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(New AuditEntry With {
                            .Id = Convert.ToInt64(r("id")),
                            .CreatedAt = Convert.ToDateTime(r("created_at")),
                            .Username = Convert.ToString(r("username")),
                            .Action = Convert.ToString(r("action")),
                            .Description = Convert.ToString(r("description")),
                            .OldValues = Convert.ToString(r("old_values")),
                            .NewValues = Convert.ToString(r("new_values"))})
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Shortcut for building value lists: Values("status", "Pending", "role", "Staff").</summary>
    Public Shared Function Values(ParamArray pairs As Object()) As Dictionary(Of String, Object)
        Dim d As New Dictionary(Of String, Object)
        For i As Integer = 0 To pairs.Length - 2 Step 2
            d(Convert.ToString(pairs(i), CultureInfo.InvariantCulture)) = pairs(i + 1)
        Next
        Return d
    End Function

    ''' <summary>Small JSON writer for flat key/value lists (strings, numbers, booleans, dates, null).</summary>
    Public Shared Function ToJson(values As IDictionary(Of String, Object)) As String
        Dim sb As New StringBuilder("{")
        Dim first As Boolean = True
        For Each kv In values
            If Not first Then sb.Append(","c)
            first = False
            sb.Append(Quote(kv.Key)).Append(":"c)
            Dim v As Object = kv.Value
            If v Is Nothing OrElse TypeOf v Is DBNull Then
                sb.Append("null")
            ElseIf TypeOf v Is Boolean Then
                sb.Append(If(CBool(v), "true", "false"))
            ElseIf TypeOf v Is Integer OrElse TypeOf v Is Long OrElse TypeOf v Is Decimal OrElse TypeOf v Is Double Then
                sb.Append(Convert.ToString(v, CultureInfo.InvariantCulture))
            ElseIf TypeOf v Is DateTime Then
                sb.Append(Quote(CDate(v).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)))
            Else
                sb.Append(Quote(Convert.ToString(v, CultureInfo.InvariantCulture)))
            End If
        Next
        Return sb.Append("}"c).ToString()
    End Function

    Private Shared Function Quote(s As String) As String
        Dim sb As New StringBuilder("""")
        For Each c As Char In If(s, "")
            Select Case c
                Case """"c : sb.Append("\""")
                Case "\"c : sb.Append("\\")
                Case ControlChars.Cr : sb.Append("\r")
                Case ControlChars.Lf : sb.Append("\n")
                Case ControlChars.Tab : sb.Append("\t")
                Case Else
                    If AscW(c) < 32 Then
                        sb.Append("\u").Append(AscW(c).ToString("x4"))
                    Else
                        sb.Append(c)
                    End If
            End Select
        Next
        Return sb.Append(""""c).ToString()
    End Function

    Private Shared Function Truncate(text As String, length As Integer) As String
        If text Is Nothing Then Return ""
        Return If(text.Length <= length, text, text.Substring(0, length))
    End Function

End Class
