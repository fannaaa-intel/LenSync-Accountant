Imports MySql.Data.MySqlClient

''' <summary>In-app alerts (notifications table). The dashboard (Phase 3) shows them.</summary>
Public NotInheritable Class NotificationRepository

    Private Sub New()
    End Sub

    ''' <summary>Adds an alert; a second alert with the same dedupeKey is silently skipped.</summary>
    Public Shared Sub Add(notificationType As String, title As String, message As String,
                          relatedTable As String, relatedId As Integer?, targetRole As String, dedupeKey As String)
        Const sql As String =
            "INSERT IGNORE INTO notifications (notification_type, title, message, related_table, related_id, target_role, dedupe_key) " &
            "VALUES (@type, @title, @msg, @tbl, @rid, @role, @key)"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@type", notificationType)
                cmd.Parameters.AddWithValue("@title", title)
                cmd.Parameters.AddWithValue("@msg", message)
                cmd.Parameters.AddWithValue("@tbl", If(relatedTable, CObj(DBNull.Value)))
                cmd.Parameters.AddWithValue("@rid", If(relatedId.HasValue, CObj(relatedId.Value), DBNull.Value))
                cmd.Parameters.AddWithValue("@role", targetRole)
                cmd.Parameters.AddWithValue("@key", If(dedupeKey, CObj(DBNull.Value)))
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

End Class
