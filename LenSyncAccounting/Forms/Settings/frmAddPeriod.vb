''' <summary>Add an accounting period: one calendar month (Settings > Accounting Periods).</summary>
Public Class frmAddPeriod
    Inherits frmCardDialog

    Private ReadOnly cboMonth As New RoundedDropDown With {.Items = Globalization.CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray()}
    Private ReadOnly cboYear As New RoundedDropDown()
    Private ReadOnly _years As Integer()

    Public ReadOnly Property SavedId As Integer

    Public Sub New(suggested As Date)
        ContentWidth96 = 400
        SetHeader("Settings · Accounting Periods", "Add accounting period",
                  "Periods are calendar months. Transactions dated in a period can be changed until the period is closed.")
        _years = Enumerable.Range(suggested.Year - 3, 7).ToArray()
        cboYear.Items = _years.Select(Function(y) y.ToString(Globalization.CultureInfo.InvariantCulture)).ToArray()
        cboYear.SelectedIndex = Array.IndexOf(_years, suggested.Year)
        cboMonth.SelectedIndex = suggested.Month - 1
        AddControlPair("Month", cboMonth, "Year", cboYear)
        SetButtons("Add period", "Cancel")
        TrackInputs(cboMonth, cboYear)
    End Sub

    Protected Overrides Async Sub OnPrimaryClick()
        Dim y As Integer = _years(Math.Max(0, cboYear.SelectedIndex)), m As Integer = cboMonth.SelectedIndex + 1
        SetBusy(True, "Adding…")
        Dim failure As String = Nothing
        Dim id As Integer
        Try
            id = Await Task.Run(Function() PeriodRepository.AddMonth(y, m))
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySql.Data.MySqlClient.MySqlException
            AppLog.Error("Adding the period failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            Return
        End If
        _SavedId = id
        DialogResult = DialogResult.OK
        Close()
    End Sub

End Class

