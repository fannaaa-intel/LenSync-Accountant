Imports MySql.Data.MySqlClient

''' <summary>
''' One fixed asset (administrator, Phase 7.5): its details, month-by-month depreciation schedule and audit
''' trail, with Dispose for an active asset. Fixed-size modal; everything loads off the UI thread.
''' </summary>
Public Class frmFixedAssetDetails
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 920
    Private Const Height96 As Integer = 620
    Private Const Pad96 As Integer = 28

    Private ReadOnly _id As Integer
    Private _asset As FixedAssetRow
    Private _schedule As New List(Of DepreciationScheduleLine)
    Private _history As New List(Of AuditEntry)
    Private _error As String
    Private _loading As Boolean = True
    Private _changed As Boolean

    Private ReadOnly swTabs As New SegmentedSwitch()
    Private ReadOnly fields As New DetailFieldColumns()
    Private ReadOnly dgvSchedule As New ThemedGrid()
    Private ReadOnly dgvHistory As New ThemedGrid()
    Private ReadOnly btnDispose As New RoundedButton()
    Private ReadOnly btnClose As New RoundedButton()

    Public Event DataLoaded As EventHandler

    Public Sub New(id As Integer, Optional startTab As Integer = 0)
        _id = id
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        ClientSize = New Size(UiHelper.Dpi(Width96), UiHelper.Dpi(Height96))
        Text = "Fixed asset"
        KeyPreview = True

        swTabs.Items = {"Details", "Depreciation schedule", "History"}
        swTabs.AccessibleName = "Section"
        swTabs.SelectedIndex = Math.Max(0, Math.Min(2, startTab))
        AddHandler swTabs.SelectedIndexChanged, Sub(s, e) ShowTab()
        fields.BackColor = UiTheme.White

        dgvSchedule.AccessibleName = "Depreciation schedule"
        dgvSchedule.EmptyText = "No schedule."
        dgvSchedule.AddColumn("colMonth", "Month", 16, 100)
        dgvSchedule.AddColumn("colAmount", "Depreciation", 16, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvSchedule.AddColumn("colToDate", "To Date", 16, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvSchedule.AddColumn("colBook", "Book Value After", 18, 120, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvSchedule.AddColumn("colEntry", "Entry", 14, 90)
        dgvSchedule.AddColumn("colState", "Status", 20, 110)

        dgvHistory.AccessibleName = "History"
        dgvHistory.EmptyText = "No history recorded for this asset yet."
        dgvHistory.AddColumn("colWhen", "When", 15, 130, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvHistory.AddColumn("colUser", "User", 10, 80)
        dgvHistory.AddColumn("colAction", "Action", 11, 90)
        dgvHistory.AddColumn("colWhat", "Description", 50, 200)

        btnDispose.Text = "Dispose…"
        btnDispose.ButtonStyle = RoundedButtonStyle.Danger
        btnDispose.Enabled = False
        AddHandler btnDispose.Click, Sub(s, e) DisposeAsset()
        btnClose.Text = "Close"
        btnClose.ButtonStyle = RoundedButtonStyle.Secondary
        btnClose.DialogResult = DialogResult.Cancel
        CancelButton = btnClose

        Controls.AddRange(New Control() {swTabs, fields, dgvSchedule, dgvHistory, btnDispose, btnClose})
        ArrangeControls()
        ShowTab()
        ResumeLayout(False)
    End Sub

    ''' <summary>Shows the asset (administrators only). Returns True when it was disposed of (reload the list).</summary>
    Public Shared Function ShowFor(owner As IWin32Window, id As Integer, Optional startTab As Integer = 0) As Boolean
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(owner, "Administrators only", "Fixed assets are for the administrator (owner) only.")
            Return False
        End If
        Using dlg As New frmFixedAssetDetails(id, startTab)
            dlg.ShowDialog(owner)
            Return dlg._changed
        End Using
    End Function

    ''' <summary>Asks for the disposal date and reason, then disposes of the asset. True when done.</summary>
    Public Shared Function AskDispose(owner As IWin32Window, a As FixedAssetRow) As Boolean
        Using dlg As New frmDisposeAsset(a)
            Return dlg.ShowDialog(owner) = DialogResult.OK
        End Using
    End Function

    Public ReadOnly Property Asset As FixedAssetRow
        Get
            Return _asset
        End Get
    End Property

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    Private ReadOnly Property HeaderBottom As Integer
        Get
            Return Dpi(4) + Dpi(22) + UiTheme.FontCaption.Height + Dpi(4) + UiTheme.FontTitle.Height + Dpi(2) + UiTheme.FontBody.Height
        End Get
    End Property

    Private Sub ArrangeControls()
        Dim pad As Integer = Dpi(Pad96)
        Dim w As Integer = ClientSize.Width - pad * 2
        Dim y As Integer = HeaderBottom + Dpi(16)
        swTabs.Bounds = New Rectangle(pad, y, Math.Max(swTabs.PreferredWidth(), Dpi(460)), Dpi(38))
        y = swTabs.Bottom + Dpi(16)
        Dim btnH As Integer = Dpi(40)
        Dim btnW As Integer = Dpi(110)
        btnClose.Bounds = New Rectangle(ClientSize.Width - pad - btnW, ClientSize.Height - Dpi(20) - btnH, btnW, btnH)
        btnDispose.Bounds = New Rectangle(btnClose.Left - Dpi(8) - Dpi(120), btnClose.Top, Dpi(120), btnH)
        Dim content As New Rectangle(pad, y, w, btnClose.Top - Dpi(16) - y)
        fields.Bounds = content
        dgvSchedule.Bounds = content
        dgvHistory.Bounds = content
    End Sub

    Private Sub ShowTab()
        Dim i As Integer = Math.Max(0, swTabs.SelectedIndex)
        fields.Visible = i = 0
        dgvSchedule.Visible = i = 1
        dgvHistory.Visible = i = 2
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, 0, 0, ClientSize.Width, Dpi(4))
        End Using
        Dim pad As Integer = Dpi(Pad96)
        Dim y As Integer = Dpi(4) + Dpi(22)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim a As FixedAssetRow = _asset
        UiHelper.DrawSpaced(g, "FIXED ASSET" & If(a Is Nothing, "", "  ·  " & a.Category.ToUpperInvariant()), UiTheme.FontCaption, UiTheme.DarkGold, pad, y,
                            UiHelper.Dpi(1.6F))
        y += UiTheme.FontCaption.Height + Dpi(4)
        Dim title As String = If(a Is Nothing, If(_loading, "Loading…", "Asset not available"), a.AssetNo)
        TextRenderer.DrawText(g, title, UiTheme.FontTitle, New Point(pad - Dpi(2), y), UiTheme.TextPrimary, one)
        If a IsNot Nothing Then
            Dim x As Integer = pad + UiHelper.TextWidth(g, title, UiTheme.FontTitle) + Dpi(12)
            Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(a.Status)
            Dim pw As Integer = UiHelper.TextWidth(g, a.Status, UiTheme.FontLabel) + Dpi(22)
            Dim ph As Integer = Dpi(26)
            ThemedGrid.DrawPill(g, New Rectangle(x, y + (UiTheme.FontTitle.Height - ph) \ 2, pw, ph), a.Status, UiTheme.FontLabel, colors.Item1, colors.Item2)
        End If
        y += UiTheme.FontTitle.Height + Dpi(2)
        Dim subtitle As String = If(a Is Nothing, If(_error, ""),
                                    $"{a.AssetName}  ·  cost {Formatters.Peso(a.Cost)}  ·  book value {Formatters.Peso(a.BookValue)}")
        TextRenderer.DrawText(g, subtitle, UiTheme.FontBody, New Rectangle(pad, y, ClientSize.Width - pad * 2, UiTheme.FontBody.Height),
                              If(_error Is Nothing, UiTheme.TextMuted, UiTheme.Danger), one)
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        LoadAll()
    End Sub

    Private Async Sub LoadAll()
        Dim id As Integer = _id
        Try
            Dim loaded = Await Task.Run(Function() Tuple.Create(FixedAssetRepository.GetAsset(id), FixedAssetRepository.GetSchedule(id),
                                                               FixedAssetRepository.GetHistory(id)))
            _asset = loaded.Item1
            _schedule = loaded.Item2
            _history = loaded.Item3
            If _asset Is Nothing Then _error = "This asset no longer exists."
        Catch ex As ActionRefusedException
            _error = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Fixed asset load failed.", ex)
            _error = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _loading = False
        ShowData()
        Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowData()
        Dim a As FixedAssetRow = _asset
        btnDispose.Enabled = a IsNot Nothing AndAlso a.IsActive AndAlso Session.IsAdmin
        If a Is Nothing Then
            fields.SetColumns(New List(Of List(Of DetailField)))
            Return
        End If
        Text = "Fixed asset " & a.AssetNo
        Dim d = Function(x As Date?) If(x.HasValue, x.Value.ToString("MMM d, yyyy", Formatters.Culture), "—")
        Dim asset As New List(Of DetailField) From {
            DetailField.Heading("Asset"),
            New DetailField("Asset no.", a.AssetNo),
            New DetailField("Name", a.AssetName, wrap:=True),
            New DetailField("Category", a.Category),
            New DetailField("Purchased", d(a.PurchaseDate)),
            New DetailField("From expense", If(a.ExpenseNo.Length > 0, a.ExpenseNo, "—")),
            New DetailField("Supplier", If(a.SupplierName.Length > 0, a.SupplierName, "—"))}
        If a.Notes.Length > 0 Then asset.Add(New DetailField("Notes", a.Notes, wrap:=True))
        Dim dep As New List(Of DetailField) From {
            DetailField.Heading("Depreciation (straight-line)"),
            New DetailField("Cost", Formatters.Peso(a.Cost)),
            New DetailField("Salvage value", Formatters.Peso(a.SalvageValue)),
            New DetailField("Useful life", a.UsefulLifeMonths & " months"),
            New DetailField("Per month", Formatters.Peso(a.MonthlyAmount)),
            New DetailField("Schedule", FixedAssetRules.MonthName(a.DepreciationStart) & " to " & FixedAssetRules.MonthName(a.LastMonth), wrap:=True),
            New DetailField("Accounts", $"{FixedAssetRules.DepreciationAccountCode} Depreciation Expense / {FixedAssetRules.AccumulatedAccountCode} Accumulated Depreciation", wrap:=True)}
        Dim now As New List(Of DetailField) From {
            DetailField.Heading("In the books now"),
            New DetailField("Accumulated", Formatters.Peso(a.Accumulated)),
            New DetailField("Book value", Formatters.Peso(a.BookValue), UiTheme.Success),
            New DetailField("Last posted", If(a.LastPostedMonth.HasValue, FixedAssetRules.MonthName(a.LastPostedMonth.Value), "None yet"))}
        If a.Pending > 0D Then now.Add(New DetailField("In drafts", Formatters.Peso(a.Pending) & " (counts once posted)", UiTheme.DarkGold, wrap:=True))
        now.Add(New DetailField("Status", a.Status, If(a.IsActive, UiTheme.Success, UiTheme.TextMuted)))
        If Not a.IsActive Then
            now.Add(New DetailField("Disposed", d(a.DisposedDate) & If(a.DisposedBy.Length > 0, " by " & a.DisposedBy, ""), wrap:=True))
            now.Add(New DetailField("Reason", a.DisposeReason, wrap:=True))
        End If
        now.Add(New DetailField("Capitalised by", If(a.CreatedBy.Length > 0, a.CreatedBy, "—")))
        now.Add(New DetailField("Capitalised on", a.CreatedAt.ToString("MMM d, yyyy h:mm tt", Formatters.Culture)))
        fields.SetColumns(New List(Of List(Of DetailField)) From {asset, dep, now})

        dgvSchedule.Rows.Clear()
        For Each l In _schedule
            dgvSchedule.Rows.Add(l.Month.ToString("MMM yyyy", Formatters.Culture), l.Scheduled, l.ScheduledToDate, l.BookValueAfter,
                                 If(l.EntryNo.Length > 0, l.EntryNo, "—"), If(l.State.Length > 0, l.State, "Not run yet"))
        Next
        dgvSchedule.ClearSelection()
        dgvHistory.Rows.Clear()
        For Each h In _history
            dgvHistory.Rows.Add(h.CreatedAt, h.Username, h.Action, h.Description)
        Next
        dgvHistory.ClearSelection()
    End Sub

    Private Sub DisposeAsset()
        If _asset Is Nothing OrElse Not _asset.IsActive Then Return
        If AskDispose(Me, _asset) Then
            _changed = True
            LoadAll()
        End If
    End Sub

End Class

''' <summary>Dispose of a fixed asset (administrator): disposal date and reason. No depreciation after that month.</summary>
Public Class frmDisposeAsset
    Inherits frmBaseDialog

    Private ReadOnly _asset As FixedAssetRow
    Private ReadOnly lblTitle As New Label()
    Private ReadOnly lblSub As New Label()
    Private ReadOnly lblDate As New Label()
    Private ReadOnly dtpDate As New RoundedDatePicker()
    Private ReadOnly lblReason As New Label()
    Private ReadOnly txtReason As New RoundedTextBox()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly btnCancel As New RoundedButton()
    Private ReadOnly btnOk As New RoundedButton()
    Private _busy As Boolean

    Public Sub New(a As FixedAssetRow)
        _asset = a
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        Text = "Dispose of " & a.AssetNo
        lblTitle.Font = UiTheme.FontTitle
        lblTitle.ForeColor = UiTheme.TextPrimary
        lblTitle.AutoSize = True
        lblTitle.Text = "Dispose of " & a.AssetNo
        lblSub.Font = UiTheme.FontBody
        lblSub.ForeColor = UiTheme.TextMuted
        lblSub.Text = $"{a.AssetName}  ·  book value {Formatters.Peso(a.BookValue)}." & Environment.NewLine &
                      "Sold, broken or lost: it isn't depreciated after the disposal month. The asset stays in the register (Disposed)."
        For Each l In {lblDate, lblReason}
            l.Font = UiTheme.FontLabel
            l.ForeColor = UiTheme.TextPrimary
            l.AutoSize = True
        Next
        lblDate.Text = "Disposal date *"
        lblReason.Text = "Reason *"
        dtpDate.SetDate(Date.Today)
        dtpDate.AccessibleName = "Disposal date"
        txtReason.MaxLength = 255
        txtReason.PlaceholderText = "e.g. Sold to another studio; Dropped and beyond repair"
        txtReason.AccessibleName = "Reason"
        ntcNotice.Visible = False
        btnCancel.Text = "Cancel"
        btnCancel.ButtonStyle = RoundedButtonStyle.Secondary
        btnCancel.DialogResult = DialogResult.Cancel
        CancelButton = btnCancel
        btnOk.Text = "Dispose"
        btnOk.ButtonStyle = RoundedButtonStyle.Danger
        AddHandler btnOk.Click, Sub(s, e) Save()
        Controls.AddRange(New Control() {lblTitle, lblSub, lblDate, dtpDate, lblReason, txtReason, ntcNotice, btnCancel, btnOk})
        Arrange()
        TrackInputs(dtpDate, txtReason)
        ResumeLayout(False)
    End Sub

    Private Sub Arrange()
        Dim pad As Integer = UiHelper.Dpi(28)
        Dim w As Integer = UiHelper.Dpi(560)
        Dim inner As Integer = w - pad * 2
        Dim y As Integer = UiHelper.Dpi(24)
        lblTitle.Location = New Point(pad - UiHelper.Dpi(3), y)
        y += lblTitle.PreferredHeight + UiHelper.Dpi(2)
        lblSub.Bounds = New Rectangle(pad, y, inner, UiTheme.FontBody.Height * 3 + UiHelper.Dpi(4))
        y = lblSub.Bottom + UiHelper.Dpi(12)
        lblDate.Location = New Point(pad, y)
        dtpDate.Bounds = New Rectangle(pad, y + lblDate.PreferredHeight + UiHelper.Dpi(5), UiHelper.Dpi(180), UiHelper.Dpi(40))
        y = dtpDate.Bottom + UiHelper.Dpi(12)
        lblReason.Location = New Point(pad, y)
        txtReason.Bounds = New Rectangle(pad, y + lblReason.PreferredHeight + UiHelper.Dpi(5), inner, UiHelper.Dpi(40))
        y = txtReason.Bottom + UiHelper.Dpi(18)
        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(pad, y, inner, ntcNotice.PreferredHeightFor(inner))
            y = ntcNotice.Bottom + UiHelper.Dpi(14)
        End If
        Dim bh As Integer = UiHelper.Dpi(40)
        btnOk.Bounds = New Rectangle(pad + inner - UiHelper.Dpi(120), y, UiHelper.Dpi(120), bh)
        btnCancel.Bounds = New Rectangle(btnOk.Left - UiHelper.Dpi(8) - UiHelper.Dpi(110), y, UiHelper.Dpi(110), bh)
        ClientSize = New Size(w, y + bh + UiHelper.Dpi(22))
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Using b As New SolidBrush(UiTheme.Gold)
            e.Graphics.FillRectangle(b, 0, 0, ClientSize.Width, UiHelper.Dpi(4))
        End Using
    End Sub

    Private Async Sub Save()
        If _busy Then Return
        Dim why As String = txtReason.Text.Trim()
        If why.Length = 0 Then
            txtReason.HasError = True
            ShowNotice(MessageKind.Warning, "Type the reason (sold, broken, lost…).")
            Return
        End If
        Dim id As Integer = _asset.Id
        Dim d As Date = dtpDate.Value.Date
        _busy = True
        btnOk.Enabled = False
        btnCancel.Enabled = False
        UseWaitCursor = True
        Dim refused As String = Nothing
        Try
            Await Task.Run(Sub() FixedAssetRepository.Dispose(id, d, why))
        Catch ex As ActionRefusedException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Disposing of the asset failed.", ex)
            refused = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        btnOk.Enabled = True
        btnCancel.Enabled = True
        If refused IsNot Nothing Then
            ShowNotice(MessageKind.Warning, refused)
        Else
            DialogResult = DialogResult.OK
            Close()
        End If
    End Sub

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcNotice.ShowMessage(kind, message)
        ntcNotice.Visible = True
        Arrange()
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _busy Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

End Class
