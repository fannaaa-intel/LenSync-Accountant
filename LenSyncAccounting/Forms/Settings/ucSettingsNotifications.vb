''' <summary>
''' Settings > Notifications: which dashboard "Needs attention" alerts show. No low-cash alert (decided 2026-12-08:
''' LenSync keeps no cash balance yet).
''' </summary>
Public Class ucSettingsNotifications
    Inherits SettingsPanelBase

    Private ReadOnly tglBalances As New ToggleSwitch With {.Text = "Receivables due"}
    Private ReadOnly tglPayables As New ToggleSwitch With {.Text = "Payables due"}
    Private ReadOnly tglUnverified As New ToggleSwitch With {.Text = "Imports and payments to approve"}
    Private ReadOnly tglDuplicates As New ToggleSwitch With {.Text = "Likely duplicates"}
    Private ReadOnly btnSave As RoundedButton = NewButton("Save changes", RoundedButtonStyle.Primary)
    Private ReadOnly ntc As New NoticeBar()
    Private _settings As StudioSettings

    Public Sub New()
        Dim card As SettingsCard = AddCard("Dashboard alerts", "Shown in the ""Needs attention"" tile of the administrator's dashboard. Staff have their own dashboard, with their approved and rejected items.")
        card.AddToggle(tglBalances, "Invoices from the Billing System with a balance still to collect (in red when any is overdue).")
        card.AddToggle(tglPayables, "Supplier bills not fully paid (overdue ones in red).")
        card.AddToggle(tglUnverified, "Imported income, expenses and bill payments the administrator hasn't approved yet: they don't count in reports until approved.")
        card.AddToggle(tglDuplicates, "Imports flagged as likely duplicates.")
        card.AddHint("Journal entries to post and depreciation due always show for the administrator. A low-cash alert needs cash balances, which LenSync doesn't keep yet.")
        card.AddNotice(ntc)
        card.AddButtons(False, btnSave)
        AddHandler btnSave.Click, Sub(s, e) Save()
    End Sub

    Public Overrides Async Sub LoadData()
        Dim s As StudioSettings = Nothing
        Dim failure As String = Await Run(Sub() s = SettingsRepository.GetAll())
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            MarkLoaded()
            Return
        End If
        s.Logo?.Dispose()
        s.Logo = Nothing
        _settings = s
        tglBalances.Checked = s.NotifyCustomerBalances
        tglPayables.Checked = s.NotifySupplierPayables
        tglUnverified.Checked = s.NotifyUnverified
        tglDuplicates.Checked = s.NotifyDuplicates
        MarkLoaded()
    End Sub

    Private Async Sub Save()
        If _settings Is Nothing OrElse IsBusy Then Return
        HideNotice(ntc)
        Dim s As StudioSettings = _settings.CloneWithoutImage()
        s.NotifyCustomerBalances = tglBalances.Checked
        s.NotifySupplierPayables = tglPayables.Checked
        s.NotifyUnverified = tglUnverified.Checked
        s.NotifyDuplicates = tglDuplicates.Checked
        Dim changed As Integer
        Dim failure As String = Await Run(Sub() changed = SettingsRepository.SaveNotifications(s))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            Return
        End If
        _settings = s
        Notify(ntc, MessageKind.Success, If(changed = 0, "Nothing to save: no changes.", "Saved. The dashboard shows the new choice when you go back to it."))
        RaiseSaved()
    End Sub

End Class
