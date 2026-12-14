''' <summary>
''' Settings > Accounting Periods: add a month, close it (read-only from then on) and reopen it with a reason.
''' PeriodRepository checks the administrator, keeps the order (close oldest first, reopen latest first) and writes
''' the audit trail; the database triggers protect the closed months.
''' </summary>
Public Class ucSettingsPeriods
    Inherits SettingsPanelBase

    Private ReadOnly dgvPeriods As New ThemedGrid()
    Private ReadOnly btnAddPeriod As RoundedButton = NewButton("Add period", RoundedButtonStyle.Secondary, Icons.Add)
    Private ReadOnly btnClosePeriod As RoundedButton = NewButton("Close period", RoundedButtonStyle.Primary, Icons.Lock)
    Private ReadOnly btnReopenPeriod As RoundedButton = NewButton("Reopen…", RoundedButtonStyle.Danger)
    Private ReadOnly ntcPeriods As New NoticeBar()

    Private _periods As New List(Of PeriodRow)

    Public Sub New()
        Dim periods As SettingsCard = AddCard("Accounting periods", "A closed period is read-only: nothing dated in it can be added, changed, approved or posted.")
        SetupGrid(dgvPeriods, "No accounting periods yet: add the first month.")
        dgvPeriods.AddColumn("name", "Period", 18, 130)
        dgvPeriods.AddColumn("dates", "Dates", 18, 130)
        dgvPeriods.AddColumn("status", "Status", 10, 80)
        dgvPeriods.AddColumn("closed", "Closed", 24, 160)
        dgvPeriods.AddColumn("note", "Note / reopen reason", 30, 160)
        periods.AddFull(dgvPeriods, Function(w) GridHeight(dgvPeriods, 12), 10)
        periods.AddHint("Close periods in order once their month has ended. Reopening needs a reason, goes latest first, and is recorded in the audit trail.")
        periods.AddNotice(ntcPeriods)
        periods.AddButtons(False, btnReopenPeriod, btnClosePeriod, btnAddPeriod)
        AddHandler dgvPeriods.SelectionChanged, Sub(s, e) UpdateButtons()
        AddHandler btnAddPeriod.Click, Sub(s, e) AddPeriod()
        AddHandler btnClosePeriod.Click, Sub(s, e) ClosePeriod()
        AddHandler btnReopenPeriod.Click, Sub(s, e) ReopenPeriod()
        AddHandler dgvPeriods.CellPainting, AddressOf PaintStatusPill
        UpdateButtons()
    End Sub

    Private Function SelectedPeriod() As PeriodRow
        Return If(dgvPeriods.CurrentRow Is Nothing, Nothing, TryCast(dgvPeriods.CurrentRow.Tag, PeriodRow))
    End Function

    Public ReadOnly Property Periods As List(Of PeriodRow)
        Get
            Return _periods
        End Get
    End Property

#Region "Loading"

    Public Overrides Async Sub LoadData()
        Dim per As List(Of PeriodRow) = Nothing
        Dim failure As String = Await Run(Sub() per = PeriodRepository.List())
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
        Else
            FillPeriods(per)
        End If
        MarkLoaded()
    End Sub

    Private Sub FillPeriods(per As List(Of PeriodRow))
        _periods = per
        dgvPeriods.Rows.Clear()
        For Each p In per
            Dim closed As String = If(p.IsClosed AndAlso p.ClosedAt.HasValue, $"{Formatters.StudioDate(p.ClosedAt.Value)} · {p.ClosedByName}",
                                      If(p.ReopenedAt.HasValue, $"Reopened {Formatters.StudioDate(p.ReopenedAt.Value)} · {p.ReopenedByName}", "—"))
            Dim note As String = If(Not p.IsClosed AndAlso p.ReopenReason.Length > 0, "Reopened: " & p.ReopenReason, p.Notes)
            Dim i As Integer = dgvPeriods.Rows.Add(p.Name, Formatters.DateRange(p.StartDate, p.EndDate), p.Status, closed, note)
            dgvPeriods.Rows(i).Tag = p
        Next
        UpdateButtons()
        RelayoutCards()
    End Sub

#End Region

#Region "Actions"

    Private Sub UpdateButtons()
        Dim p As PeriodRow = SelectedPeriod()
        btnClosePeriod.Enabled = p IsNot Nothing AndAlso Not p.IsClosed
        btnReopenPeriod.Enabled = p IsNot Nothing AndAlso p.IsClosed
    End Sub

    Private Async Sub AddPeriod()
        If IsBusy Then Return
        Dim suggested As Date = Date.Today
        Dim failure As String = Await Run(Sub() suggested = PeriodRepository.NextMonthStart())
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Using dlg As New frmAddPeriod(suggested)
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
        End Using
        Notify(ntcPeriods, MessageKind.Success, "Period added.")
        LoadData()
    End Sub

    Private Async Sub ClosePeriod()
        Dim p As PeriodRow = SelectedPeriod()
        If p Is Nothing OrElse p.IsClosed OrElse IsBusy Then Return
        Dim check As PeriodCloseCheck = Nothing
        Dim failure As String = Await Run(Sub() check = PeriodRepository.GetCloseCheck(p.Id))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Dim message As String = $"After closing, nothing dated {Formatters.DateRange(p.StartDate, p.EndDate)} can be added, changed, approved or posted."
        If check.HasOpenItems Then message &= $" Still open in this period: {check.Describe()}. They stay out of the reports once it is closed."
        Dim note As String = frmTextPrompt.Ask(FindForm(), "Settings · Accounting Periods", $"Close {p.Name}?", message, "Note", "e.g. Reviewed with the owner", "Close period")
        If note Is Nothing Then Return
        failure = Await Run(Sub() PeriodRepository.Close(p.Id, note))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Notify(ntcPeriods, MessageKind.Success, $"{p.Name} is closed.")
        LoadData()
    End Sub

    Private Async Sub ReopenPeriod()
        Dim p As PeriodRow = SelectedPeriod()
        If p Is Nothing OrElse Not p.IsClosed OrElse IsBusy Then Return
        Dim reason As String = frmTextPrompt.Ask(FindForm(), "Settings · Accounting Periods", $"Reopen {p.Name}?",
            "Reopening lets records dated in this period be changed again. Only do it to correct a real mistake; the reason is recorded in the audit trail.",
            "Reason", "Why is the period being reopened?", "Reopen period", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim problem As String = SettingsRules.ReopenReasonProblem(reason)
        If problem IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, problem)
            Return
        End If
        Dim failure As String = Await Run(Sub() PeriodRepository.Reopen(p.Id, reason))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntcPeriods, MessageKind.Error, failure)
            Return
        End If
        Notify(ntcPeriods, MessageKind.Warning, $"{p.Name} is open again. Close it once the correction is done.")
        LoadData()
    End Sub

#End Region

End Class
