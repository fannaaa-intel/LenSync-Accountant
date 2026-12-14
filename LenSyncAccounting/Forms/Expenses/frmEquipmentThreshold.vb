''' <summary>
''' Fixed Assets > Threshold: the smallest equipment expense that can be capitalised (studio_settings). Saving goes
''' through SettingsRepository (administrator, audited). Assets already in the register don't change.
''' </summary>
Public Class frmEquipmentThreshold
    Inherits frmCardDialog

    Private ReadOnly txtThreshold As RoundedTextBox = NewInput("10,000.00", 16)

    ''' <summary>The saved amount.</summary>
    Public ReadOnly Property Threshold As Decimal

    Public Sub New(current As Decimal)
        ContentWidth96 = 420
        _Threshold = current
        SetHeader("Fixed Assets", "Capitalisation threshold",
                  "An expense of this amount or more, in a category that allows it, can be recorded as equipment and depreciated. " &
                  "Smaller ones stay ordinary expenses.")
        AddField("Threshold (₱)", txtThreshold, 6)
        txtThreshold.Text = Formatters.AmountInput(current)
        SetButtons("Save changes", "Cancel")
        TrackInputs(txtThreshold)
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtThreshold.Focus()
    End Sub

    Protected Overrides Async Sub OnPrimaryClick()
        Dim amount As Decimal
        Dim problem As String = If(Formatters.TryParseAmount(txtThreshold.Text, amount), SettingsRules.ThresholdProblem(amount),
                                   "Enter the threshold as an amount, e.g. 10,000.00.")
        If problem IsNot Nothing Then
            ShowNotice(MessageKind.Error, problem)
            MarkErrors(txtThreshold)
            Return
        End If
        SetBusy(True, "Saving…")
        Dim failure As String = Nothing
        Try
            Await Task.Run(Sub() SettingsRepository.SaveEquipmentThreshold(amount))
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySql.Data.MySqlClient.MySqlException
            AppLog.Error("Saving the capitalisation threshold failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            Return
        End If
        _Threshold = amount
        DialogResult = DialogResult.OK
        Close()
    End Sub

End Class
