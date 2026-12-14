''' <summary>
''' Restore confirmation (Settings > Backup &amp; Restore): what the backup holds, what will happen, and the word
''' RESTORE typed to confirm. The restore itself runs in the section (frmBusy).
''' </summary>
Public Class frmRestoreBackup
    Inherits frmCardDialog

    Private ReadOnly txtConfirm As RoundedTextBox = NewInput("Type " & BackupService.ConfirmWord, 20)

    Public ReadOnly Property Confirmation As String
        Get
            Return txtConfirm.Text.Trim()
        End Get
    End Property

    Public Sub New(fileName As String, info As Dictionary(Of String, String))
        ContentWidth96 = 480
        Dim v = Function(k As String) As String
                    Dim s As String = Nothing
                    Return If(info IsNot Nothing AndAlso info.TryGetValue(k, s), s, "?")
                End Function
        Dim taken As String = v("created_at")
        Dim d As DateTime
        If DateTime.TryParse(taken, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.None, d) Then taken = Formatters.StudioDateTime(d)
        ' Backups made before Phase 11.8 have no schema_version.
        Dim schema As Integer
        Dim older As Boolean = info IsNot Nothing AndAlso (Not Integer.TryParse(v("schema_version"), schema) OrElse schema < SchemaMigrations.Latest)
        SetHeader("Settings · Backup & Restore", "Restore this backup?",
                  $"{fileName}" & vbCrLf &
                  $"Taken {taken} by {v("created_by")} · database {v("database")} · LenSync {v("app_version")} · {v("attachments")} attachment file(s)." & vbCrLf & vbCrLf &
                  "Everything in the database and the attachments folder is REPLACED by the backup. Records added since then are lost. " &
                  "A safety backup of the current data is taken first, and everyone is logged out afterwards." &
                  If(older, vbCrLf & vbCrLf & "This is an older backup: LenSync updates its database to this version if needed.", ""))
        AddField($"Type {BackupService.ConfirmWord} to confirm", txtConfirm, 6)
        SetButtons("Restore", "Cancel")
        TrackInputs(txtConfirm)
        btnPrimary.ButtonStyle = RoundedButtonStyle.Danger
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtConfirm.Focus()
    End Sub

    Protected Overrides Sub OnPrimaryClick()
        If Not String.Equals(Confirmation, BackupService.ConfirmWord, StringComparison.Ordinal) Then
            ShowNotice(MessageKind.Error, $"Type {BackupService.ConfirmWord} in capitals to confirm, or click Cancel.")
            MarkErrors(txtConfirm)
            Return
        End If
        DialogResult = DialogResult.OK
        Close()
    End Sub

End Class
