Imports MySql.Data.MySqlClient

''' <summary>
''' Capitalise (administrator, Phase 7.5): turns an approved equipment expense of at least the capitalisation
''' threshold (Settings) into a fixed asset. From then on it is not an expense on either basis; its cost reaches
''' the P&amp;L month by month as Depreciation Expense (Fixed Assets > Post depreciation). Its payments still reduce
''' what the studio owes the supplier.
''' </summary>
Public Class frmCapitaliseExpense
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 720
    Private Const Pad96 As Integer = 28
    Private Const FieldH96 As Integer = 40

    Private ReadOnly _id As Integer
    Private _c As CapitaliseCandidate
    Private _starts As New List(Of Date)
    Private _loadError As String
    Private _busy As Boolean
    Private _assetNo As String

    Private ReadOnly lblCaption As New Label()
    Private ReadOnly lblTitle As New Label()
    Private ReadOnly lblSub As New Label()
    Private ReadOnly txtName As New RoundedTextBox()
    Private ReadOnly cboCategory As New RoundedDropDown()
    Private ReadOnly txtSalvage As New RoundedTextBox()
    Private ReadOnly txtLife As New RoundedTextBox()
    Private ReadOnly cboStart As New RoundedDropDown()
    Private ReadOnly txtNotes As New RoundedTextBox()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly btnCancel As New RoundedButton()
    Private ReadOnly btnSave As New RoundedButton()
    Private ReadOnly labels As New Dictionary(Of Control, Label)
    Private ReadOnly tips As New ToolTip()
    Private _previewTop As Integer

    Public Event DataLoaded As EventHandler

    Public Sub New(expenseId As Integer)
        _id = expenseId
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        KeyPreview = True
        Text = "Capitalise expense"

        lblCaption.Font = UiTheme.FontCaption
        lblCaption.ForeColor = UiTheme.DarkGold
        lblCaption.AutoSize = True
        lblCaption.Text = "PAYABLES  ·  FIXED ASSET"
        lblTitle.Font = UiTheme.FontTitle
        lblTitle.ForeColor = UiTheme.TextPrimary
        lblTitle.AutoSize = True
        lblTitle.Text = "Capitalise expense"
        lblSub.Font = UiTheme.FontBody
        lblSub.ForeColor = UiTheme.TextMuted
        lblSub.AutoEllipsis = True
        lblSub.Text = "Loading…"

        txtName.MaxLength = FixedAssetRules.MaxNameLength
        cboCategory.Items = {"Loading…"}
        txtSalvage.TextAlign = HorizontalAlignment.Right
        txtSalvage.MaxLength = 16
        txtSalvage.PlaceholderText = "0.00"
        tips.SetToolTip(txtSalvage, "What the asset will still be worth at the end of its useful life (resale value). Depreciation stops there.")
        txtLife.TextAlign = HorizontalAlignment.Right
        txtLife.MaxLength = 3
        txtLife.Text = FixedAssetRules.DefaultLifeMonths.ToString(Formatters.Culture)
        tips.SetToolTip(txtLife, "How many months the studio expects to use it (60 = 5 years).")
        cboStart.Items = {"Loading…"}
        txtNotes.MaxLength = FixedAssetRules.MaxNotesLength
        txtNotes.PlaceholderText = "Optional (serial no., where it is kept…)"
        AddHandler txtName.TextChanged, Sub(s, e) txtName.HasError = False
        AddHandler txtSalvage.TextChanged, Sub(s, e) Invalidate()
        AddHandler txtLife.TextChanged, Sub(s, e) Invalidate()
        AddHandler cboStart.SelectedIndexChanged, Sub(s, e) Invalidate()
        AddHandler txtSalvage.Leave,
            Sub(s, e)
                Dim v As Decimal
                If Formatters.TryParseAmount(txtSalvage.Text, v) Then txtSalvage.Text = Formatters.AmountInput(v)
            End Sub

        ntcNotice.Visible = False
        btnCancel.Text = "Cancel"
        btnCancel.ButtonStyle = RoundedButtonStyle.Secondary
        btnCancel.DialogResult = DialogResult.Cancel
        CancelButton = btnCancel
        btnSave.Text = "Capitalise"
        btnSave.ButtonStyle = RoundedButtonStyle.Primary
        btnSave.Enabled = False
        AddHandler btnSave.Click, Sub(s, e) Save()

        Controls.AddRange(New Control() {lblCaption, lblTitle, lblSub})
        AddField("Asset name *", txtName)
        AddField("Asset category *", cboCategory)
        AddField("Salvage value", txtSalvage)
        AddField("Useful life (months) *", txtLife)
        AddField("Depreciation starts *", cboStart)
        AddField("Notes", txtNotes)
        Controls.AddRange(New Control() {ntcNotice, btnCancel, btnSave})
        Dim order As Control() = {txtName, cboCategory, txtSalvage, txtLife, cboStart, txtNotes, btnCancel, btnSave}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        ArrangeControls()
        TrackInputs(txtName, cboCategory, txtSalvage, txtLife, cboStart, txtNotes)
        ResumeLayout(False)
    End Sub

    ''' <summary>Opens the dialog (administrators only). Returns the new FA- number, or Nothing.</summary>
    Public Shared Function ShowFor(owner As IWin32Window, expenseId As Integer) As String
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(owner, "Administrators only", "Only the administrator (owner) can capitalise expenses.")
            Return Nothing
        End If
        Using dlg As New frmCapitaliseExpense(expenseId)
            Return If(dlg.ShowDialog(owner) = DialogResult.OK, dlg._assetNo, Nothing)
        End Using
    End Function

#Region "Layout"

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    Private Sub AddField(caption As String, c As Control)
        Dim lbl As New Label With {.Text = caption, .Font = UiTheme.FontLabel, .ForeColor = UiTheme.TextPrimary, .AutoSize = True}
        c.AccessibleName = caption.TrimEnd(" "c, "*"c)
        labels(c) = lbl
        Controls.Add(lbl)
        Controls.Add(c)
    End Sub

    Private Function Place(c As Control, x As Integer, y As Integer, w As Integer, h As Integer) As Integer
        Dim lbl As Label = labels(c)
        lbl.Location = New Point(x, y)
        c.Bounds = New Rectangle(x, y + lbl.PreferredHeight + Dpi(5), w, h)
        Return c.Bottom
    End Function

    Private Sub ArrangeControls()
        Dim pad As Integer = Dpi(Pad96)
        Dim w As Integer = Dpi(Width96)
        Dim inner As Integer = w - pad * 2
        Dim gap As Integer = Dpi(16)
        Dim col As Integer = (inner - gap * 2) \ 3
        Dim x2 As Integer = pad + col + gap, x3 As Integer = pad + (col + gap) * 2
        Dim fh As Integer = Dpi(FieldH96)

        Dim y As Integer = Dpi(24)
        lblCaption.Location = New Point(pad, y)
        y += lblCaption.PreferredHeight + Dpi(2)
        lblTitle.Location = New Point(pad - Dpi(3), y)
        y += lblTitle.PreferredHeight
        lblSub.Bounds = New Rectangle(pad, y, inner, UiTheme.FontBody.Height * 3 + Dpi(4))
        y = lblSub.Bottom + Dpi(14)

        Dim b As Integer = Place(txtName, pad, y, col * 2 + gap, fh)
        Place(cboCategory, x3, y, inner - (col + gap) * 2, fh)
        y = b + Dpi(12)
        b = Place(txtSalvage, pad, y, col, fh)
        Place(txtLife, x2, y, col, fh)
        Place(cboStart, x3, y, inner - (col + gap) * 2, fh)
        y = b + Dpi(12)
        y = Place(txtNotes, pad, y, inner, fh) + Dpi(16)
        _previewTop = y
        y += PreviewHeight() + Dpi(16)

        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(pad, y, inner, ntcNotice.PreferredHeightFor(inner))
            y = ntcNotice.Bottom + Dpi(14)
        End If
        Dim btnH As Integer = Dpi(40)
        Dim cw As Integer = TextRenderer.MeasureText(btnSave.Text, btnSave.Font).Width + Dpi(40)
        btnSave.Bounds = New Rectangle(pad + inner - cw, y, cw, btnH)
        btnCancel.Bounds = New Rectangle(btnSave.Left - Dpi(8) - Dpi(110), y, Dpi(110), btnH)
        ClientSize = New Size(w, y + btnH + Dpi(22))
        Invalidate()
    End Sub

    Private Shared Function PreviewHeight() As Integer
        Return UiTheme.FontSmall.Height * 2 + UiTheme.FontLabel.Height + Dpi(32)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, 0, 0, ClientSize.Width, Dpi(4))
        End Using
        If _c Is Nothing OrElse _loadError IsNot Nothing Then Return
        Dim pad As Integer = Dpi(Pad96)
        Dim inner As Integer = ClientSize.Width - pad * 2
        Dim box As New Rectangle(pad, _previewTop, inner, PreviewHeight())
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using path As Drawing2D.GraphicsPath = UiHelper.RoundedRect(box, Dpi(10)), br As New SolidBrush(UiTheme.LightGold)
            g.FillPath(br, path)
        End Using
        g.SmoothingMode = Drawing2D.SmoothingMode.Default
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim x As Integer = box.X + Dpi(14)
        Dim tw As Integer = box.Width - Dpi(28)
        Dim y As Integer = box.Y + Dpi(10)
        TextRenderer.DrawText(g, "Depreciation plan (straight-line)", UiTheme.FontSmall, New Rectangle(x, y, tw, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
        y += UiTheme.FontSmall.Height + Dpi(4)
        Dim salvage As Decimal
        Dim life As Integer
        Dim line1 As String
        Dim line2 As String
        If Formatters.TryParseAmount(If(txtSalvage.Text.Trim().Length = 0, "0", txtSalvage.Text), salvage) AndAlso
           Integer.TryParse(txtLife.Text.Trim(), life) AndAlso life >= 1 AndAlso salvage >= 0D AndAlso salvage < _c.Cost AndAlso cboStart.SelectedIndex >= 0 Then
            Dim start As Date = _starts(cboStart.SelectedIndex)
            Dim monthly As Decimal = FixedAssetRules.MonthlyAmount(_c.Cost, salvage, life)
            line1 = $"{Formatters.Peso(monthly)} a month for {life} months  ·  {FixedAssetRules.MonthName(start)} to " &
                    FixedAssetRules.MonthName(start.AddMonths(life - 1))
            line2 = $"Cost {Formatters.Peso(_c.Cost)} − salvage {Formatters.Peso(salvage)} = {Formatters.Peso(_c.Cost - salvage)} depreciated in total. " &
                    $"{_c.TransactionNo} leaves the expenses; payments on it still reduce payables."
        Else
            line1 = "Type a salvage value below the cost and a useful life of at least 1 month."
            line2 = ""
        End If
        TextRenderer.DrawText(g, line1, UiTheme.FontLabel, New Rectangle(x, y, tw, UiTheme.FontLabel.Height), UiTheme.TextPrimary, one)
        y += UiTheme.FontLabel.Height + Dpi(4)
        TextRenderer.DrawText(g, line2, UiTheme.FontSmall, New Rectangle(x, y, tw, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
    End Sub

#End Region

#Region "Loading and save"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Dim id As Integer = _id
        Try
            _c = Await Task.Run(Function() FixedAssetRepository.GetCandidate(id))
            If _c.Problem.Length > 0 Then _loadError = _c.Problem
        Catch ex As ActionRefusedException
            _loadError = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Capitalise form load failed.", ex)
            _loadError = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Capitalise form load failed.", ex)
            _loadError = "The form could not be loaded: " & ex.Message
        End Try
        If IsDisposed Then Return
        If _c IsNot Nothing AndAlso _c.TransactionNo.Length > 0 Then
            lblTitle.Text = "Capitalise " & _c.TransactionNo
            Text = "Capitalise " & _c.TransactionNo
            lblSub.Text = $"{_c.ExpenseName}  ·  {_c.CategoryName}  ·  {Formatters.Peso(_c.Cost)}, bought {_c.ExpenseDate.ToString("MMM d, yyyy", Formatters.Culture)}" &
                          If(_c.SupplierName.Length > 0, " from " & _c.SupplierName, "") & Environment.NewLine &
                          $"Capitalisation threshold: {Formatters.Peso(_c.Threshold)} (Settings). Items of at least that much are recorded as fixed assets."
        End If
        If _loadError IsNot Nothing Then
            ShowNotice(MessageKind.Warning, _loadError)
            RaiseEvent DataLoaded(Me, EventArgs.Empty)
            Return
        End If
        txtName.Text = _c.ExpenseName
        cboCategory.Items = _c.Categories.ToArray()
        ' Guess the category from the item name ("LED continuous light" → Lighting): the first 5 letters of a category in the name.
        Dim guess As Integer = _c.Categories.FindIndex(Function(x) _c.ExpenseName.IndexOf(x.Substring(0, Math.Min(5, x.Length)), StringComparison.OrdinalIgnoreCase) >= 0)
        cboCategory.SelectedIndex = Math.Max(0, guess)
        Dim first As Date = FixedAssetRules.MonthStart(_c.ExpenseDate)
        _starts = Enumerable.Range(0, 13).Select(Function(i) first.AddMonths(i)).ToList()
        cboStart.Items = _starts.Select(Function(d) FixedAssetRules.MonthName(d) & If(d = first, " (month bought)", If(d = first.AddMonths(1), " (next month)", ""))).ToArray()
        cboStart.SelectedIndex = 1
        txtSalvage.Text = Formatters.AmountInput(0D)
        btnSave.Enabled = True
        MarkClean()
        txtName.Focus()
        Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Async Sub Save()
        If _busy OrElse _loadError IsNot Nothing OrElse _c Is Nothing Then Return
        Dim salvage As Decimal
        If Not Formatters.TryParseAmount(If(txtSalvage.Text.Trim().Length = 0, "0", txtSalvage.Text), salvage) Then
            txtSalvage.HasError = True
            ShowNotice(MessageKind.Warning, "Type the salvage value (0.00 when it will be worth nothing).")
            Return
        End If
        Dim life As Integer
        If Not Integer.TryParse(txtLife.Text.Trim(), life) Then
            txtLife.HasError = True
            ShowNotice(MessageKind.Warning, "Type the useful life in months (for example 60).")
            Return
        End If
        Dim input As New CapitaliseInput With {
            .ExpenseId = _id, .AssetName = txtName.Text.Trim(),
            .Category = If(cboCategory.SelectedIndex >= 0, _c.Categories(cboCategory.SelectedIndex), ""),
            .SalvageValue = salvage, .UsefulLifeMonths = life,
            .DepreciationStart = _starts(Math.Max(0, cboStart.SelectedIndex)), .Notes = txtNotes.Text.Trim()}
        Dim problem As String = FixedAssetRepository.ValidateCapitalise(input, _c.Cost, _c.ExpenseDate)
        If problem IsNot Nothing Then
            ShowNotice(MessageKind.Warning, problem)
            Return
        End If
        If Not frmMessage.Confirm(Me, "Capitalise " & _c.TransactionNo,
                                  $"{_c.TransactionNo} ({Formatters.Peso(_c.Cost)}) becomes a fixed asset and stops counting as an expense. " &
                                  "Its cost reaches the P&L month by month as depreciation once you post it. This can't be undone here.",
                                  "Capitalise", "Cancel") Then Return
        _busy = True
        btnSave.Enabled = False
        btnCancel.Enabled = False
        btnSave.Text = "Saving…"
        UseWaitCursor = True
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Try
            _assetNo = Await Task.Run(Function() FixedAssetRepository.Capitalise(input))
        Catch ex As ActionRefusedException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Capitalising failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        btnSave.Text = "Capitalise"
        btnSave.Enabled = True
        btnCancel.Enabled = True
        If refused IsNot Nothing Then
            ShowNotice(MessageKind.Warning, refused)
        ElseIf failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
        Else
            DialogResult = DialogResult.OK
            Close()
        End If
    End Sub

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcNotice.ShowMessage(kind, message)
        ntcNotice.Visible = True
        ArrangeControls()
    End Sub

#End Region

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _busy Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
