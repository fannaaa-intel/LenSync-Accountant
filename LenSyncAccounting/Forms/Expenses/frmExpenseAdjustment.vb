Imports MySql.Data.MySqlClient

''' <summary>
''' Expense Adjustment (administrator): corrects an approved expense's category and/or amount WITHOUT changing
''' the record. It creates a Draft journal entry with balanced lines (ledger accounts) and an
''' expense_adjustments row; the totals change only when an administrator posts the entry in Journal Entries.
''' The preview shows the exact lines that will be written (the repository builds them with the same plan).
''' </summary>
Public Class frmExpenseAdjustment
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 820
    Private Const Pad96 As Integer = 28
    Private Const FieldH96 As Integer = 40
    Private Shared ReadOnly KindNames As String() = {"Category", "Amount", "Category and amount"}
    Private Shared ReadOnly KindValues As String() = {ExpenseRules.AdjustReclassification, ExpenseRules.AdjustAmount, ExpenseRules.AdjustBoth}

    Private ReadOnly _id As Integer
    Private _state As ExpenseBookState
    Private _options As ExpenseFormOptions
    Private _categories As New List(Of ExpenseCategoryItem)
    Private _balancing As New List(Of LedgerAccount)
    Private _plan As AdjustmentPlan
    Private _planProblem As String = ""
    Private _loadError As String
    Private _busy As Boolean
    Private _entryNo As String

    Private ReadOnly lblCaption As New Label()
    Private ReadOnly lblTitle As New Label()
    Private ReadOnly lblSub As New Label()
    Private ReadOnly swKind As New SegmentedSwitch()
    Private ReadOnly cboCategory As New RoundedDropDown()
    Private ReadOnly txtAmount As New RoundedTextBox()
    Private ReadOnly cboAccount As New RoundedDropDown()
    Private ReadOnly dtpDate As New RoundedDatePicker()
    Private ReadOnly txtReason As New RoundedTextBox()
    Private ReadOnly dgvPreview As New ThemedGrid()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly btnCancel As New RoundedButton()
    Private ReadOnly btnCreate As New RoundedButton()
    Private ReadOnly labels As New Dictionary(Of Control, Label)
    Private ReadOnly tips As New ToolTip()
    Private _previewTop As Integer

    Public Event DataLoaded As EventHandler

    Public Sub New(expenseId As Integer)
        _id = expenseId
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        KeyPreview = True
        Text = "Expense adjustment"

        lblCaption.Font = UiTheme.FontCaption
        lblCaption.ForeColor = UiTheme.DarkGold
        lblCaption.AutoSize = True
        lblCaption.Text = "PAYABLES  ·  ADJUSTMENT (JOURNAL ENTRY)"
        lblTitle.Font = UiTheme.FontTitle
        lblTitle.ForeColor = UiTheme.TextPrimary
        lblTitle.AutoSize = True
        lblTitle.Text = "Adjust expense"
        lblSub.Font = UiTheme.FontBody
        lblSub.ForeColor = UiTheme.TextMuted
        lblSub.AutoEllipsis = True
        lblSub.Text = "Loading…"

        swKind.Items = KindNames
        swKind.SelectedIndex = 0
        swKind.AccessibleName = "What to adjust"
        AddHandler swKind.SelectedIndexChanged, Sub(s, e) OnKindChanged()
        cboCategory.Items = {"Loading…"}
        txtAmount.TextAlign = HorizontalAlignment.Right
        txtAmount.MaxLength = 16
        txtAmount.PlaceholderText = "0.00"
        cboAccount.Items = {"Loading…"}
        tips.SetToolTip(cboAccount, "Where the difference came from or is owed: cash, bank, e-wallet or accounts payable")
        tips.SetToolTip(dtpDate, "The entry's date: the totals change on this date once posted. It can't be in a closed period.")
        txtReason.Multiline = True
        txtReason.MaxLength = ExpenseRules.MaxReasonLength
        txtReason.PlaceholderText = "Why the correction is needed (goes to the audit trail)"
        AddHandler cboCategory.SelectedIndexChanged, Sub(s, e) UpdatePlan()
        AddHandler cboAccount.SelectedIndexChanged, Sub(s, e) UpdatePlan()
        AddHandler txtAmount.TextChanged, Sub(s, e) UpdatePlan()
        AddHandler txtAmount.Leave,
            Sub(s, e)
                Dim v As Decimal
                If Formatters.TryParseAmount(txtAmount.Text, v) Then txtAmount.Text = Formatters.AmountInput(v)
            End Sub
        AddHandler txtReason.TextChanged, Sub(s, e) txtReason.HasError = False

        dgvPreview.AccessibleName = "Journal entry preview"
        dgvPreview.EmptyText = ""
        dgvPreview.AddColumn("colAccount", "Account", 30, 180)
        dgvPreview.AddColumn("colWhat", "Description", 40, 200)
        dgvPreview.AddColumn("colDebit", "Debit", 15, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvPreview.AddColumn("colCredit", "Credit", 15, 110, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        AddHandler dgvPreview.CellFormatting,
            Sub(s, e)
                If e.Value IsNot Nothing AndAlso TypeOf e.Value Is Decimal AndAlso CDec(e.Value) = 0D Then
                    e.Value = ""
                    e.FormattingApplied = True
                End If
            End Sub

        ntcNotice.Visible = False
        btnCancel.Text = "Cancel"
        btnCancel.ButtonStyle = RoundedButtonStyle.Secondary
        btnCancel.DialogResult = DialogResult.Cancel
        CancelButton = btnCancel
        btnCreate.Text = "Create Draft Entry"
        btnCreate.ButtonStyle = RoundedButtonStyle.Primary
        btnCreate.Enabled = False
        AddHandler btnCreate.Click, Sub(s, e) Create()

        Controls.AddRange(New Control() {lblCaption, lblTitle, lblSub, swKind})
        AddField("Correct category *", cboCategory)
        AddField("Correct amount *", txtAmount)
        AddField("Other side (account) *", cboAccount)
        AddField("Entry date *", dtpDate)
        AddField("Reason *", txtReason)
        Controls.AddRange(New Control() {dgvPreview, ntcNotice, btnCancel, btnCreate})
        Dim order As Control() = {swKind, cboCategory, txtAmount, cboAccount, dtpDate, txtReason, btnCancel, btnCreate}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        OnKindChanged()
        TrackInputs(swKind, cboCategory, txtAmount, cboAccount, dtpDate, txtReason)
        ResumeLayout(False)
    End Sub

    ''' <summary>Opens the dialog (administrators only). Returns the new Draft JE- number, or Nothing.</summary>
    Public Shared Function ShowFor(owner As IWin32Window, expenseId As Integer) As String
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(owner, "Administrators only", "Only the administrator (owner) can adjust expense records.")
            Return Nothing
        End If
        Using dlg As New frmExpenseAdjustment(expenseId)
            Return If(dlg.ShowDialog(owner) = DialogResult.OK, dlg._entryNo, Nothing)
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
        Dim col3W As Integer = inner - (col + gap) * 2
        Dim fh As Integer = Dpi(FieldH96)

        Dim y As Integer = Dpi(24)
        lblCaption.Location = New Point(pad, y)
        y += lblCaption.PreferredHeight + Dpi(2)
        lblTitle.Location = New Point(pad - Dpi(3), y)
        y += lblTitle.PreferredHeight
        lblSub.Bounds = New Rectangle(pad, y, inner, UiTheme.FontBody.Height * 2 + Dpi(4))
        y = lblSub.Bottom + Dpi(14)
        swKind.Bounds = New Rectangle(pad, y, Math.Max(swKind.PreferredWidth(), Dpi(380)), Dpi(38))
        y = swKind.Bottom + Dpi(14)

        Dim b As Integer = Place(cboCategory, pad, y, col, fh)
        Place(txtAmount, x2, y, col, fh)
        Place(cboAccount, x3, y, col3W, fh)
        y = b + Dpi(12)
        b = Place(dtpDate, pad, y, col, fh)
        Place(txtReason, x2, y, inner - col - gap, Dpi(64))
        y = Math.Max(b, txtReason.Bottom) + Dpi(16)

        ' Preview: caption line (painted), the grid, totals line (painted).
        _previewTop = y
        y += UiTheme.FontLabel.Height + Dpi(6)
        dgvPreview.Bounds = New Rectangle(pad, y, inner, Dpi(150))
        y = dgvPreview.Bottom + Dpi(6) + UiTheme.FontSmall.Height + Dpi(14)

        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(pad, y, inner, ntcNotice.PreferredHeightFor(inner))
            y = ntcNotice.Bottom + Dpi(14)
        End If
        Dim btnH As Integer = Dpi(40)
        Dim cw As Integer = TextRenderer.MeasureText(btnCreate.Text, btnCreate.Font).Width + Dpi(40)
        btnCreate.Bounds = New Rectangle(pad + inner - cw, y, cw, btnH)
        btnCancel.Bounds = New Rectangle(btnCreate.Left - Dpi(8) - Dpi(110), y, Dpi(110), btnH)
        ClientSize = New Size(w, y + btnH + Dpi(22))
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, 0, 0, ClientSize.Width, Dpi(4))
        End Using
        Dim pad As Integer = Dpi(Pad96)
        Dim inner As Integer = ClientSize.Width - pad * 2
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        TextRenderer.DrawText(g, "Draft journal entry (preview)", UiTheme.FontLabel, New Rectangle(pad, _previewTop, inner, UiTheme.FontLabel.Height),
                              UiTheme.TextPrimary, one)
        Dim y As Integer = dgvPreview.Bottom + Dpi(6)
        Dim text As String
        Dim color As Color
        If _plan IsNot Nothing Then
            Dim balanced As Boolean = _plan.TotalDebit = _plan.TotalCredit AndAlso _plan.TotalDebit > 0D
            text = $"Debits {Formatters.Peso(_plan.TotalDebit)}  ·  Credits {Formatters.Peso(_plan.TotalCredit)}  ·  " &
                   If(balanced, "Balanced. Nothing changes until an administrator posts it in Journal Entries.", "Not balanced")
            color = If(balanced, UiTheme.Success, UiTheme.Danger)
        Else
            text = _planProblem
            color = UiTheme.TextMuted
        End If
        TextRenderer.DrawText(g, text, UiTheme.FontSmall, New Rectangle(pad, y, inner, UiTheme.FontSmall.Height), color, one)
    End Sub

#End Region

#Region "Loading and plan"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Dim id As Integer = _id
        Try
            Dim loaded = Await Task.Run(Function() Tuple.Create(ExpenseRepository.GetBookState(id), ExpenseRepository.LoadFormOptions()))
            _state = loaded.Item1
            _options = loaded.Item2
            If _state Is Nothing Then
                _loadError = "This record no longer exists. Close this window and press F5."
            ElseIf _state.IsDeleted OrElse _state.IsDuplicate OrElse Not _state.IsVerified Then
                _loadError = $"{_state.TransactionNo} isn't in the books (it is {ExpenseRules.ReviewText(_state.IsVerified, _state.IsRejected, _state.IsDuplicate, _state.IsDeleted).ToLowerInvariant()}), so there is nothing to adjust."
            ElseIf _state.DraftAdjustments > 0 Then
                _loadError = $"{_state.TransactionNo} already has an adjustment waiting to be posted. Post or void it in Journal Entries first."
            End If
        Catch ex As MySqlException
            AppLog.Error("Adjustment form load failed.", ex)
            _loadError = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Adjustment form load failed.", ex)
            _loadError = "The form could not be loaded: " & ex.Message
        End Try
        If IsDisposed Then Return
        If _state IsNot Nothing Then
            lblTitle.Text = "Adjust " & _state.TransactionNo
            Text = "Adjust expense " & _state.TransactionNo
            lblSub.Text = $"{_state.ExpenseName}  ·  in the books now: {_state.CategoryName}, {Formatters.Peso(_state.BookedAmount)}" &
                          $" ({If(_state.Method = AccountingMethod.Accrual, "accrual basis: total amount", "cash basis: amount paid")})." &
                          Environment.NewLine & "The record itself is never changed: this creates a Draft journal entry an administrator posts."
        End If
        If _loadError IsNot Nothing Then
            ShowNotice(MessageKind.Warning, _loadError)
            RaiseEvent DataLoaded(Me, EventArgs.Empty)
            Return
        End If

        _categories = _options.Categories.Where(Function(c) c.IsActive AndAlso c.Id <> _state.CategoryId).ToList()
        cboCategory.Items = {"Choose…"}.Concat(_categories.Select(Function(c) c.Name)).ToArray()
        cboCategory.SelectedIndex = 0
        _balancing = _options.Accounts.Where(Function(a) a.AccountType = "Asset" OrElse a.AccountType = "Liability" OrElse a.AccountType = "Equity").ToList()
        cboAccount.Items = _balancing.Select(Function(a) a.DisplayName).ToArray()
        Dim preferred As Integer? = If(_state.AmountPaid > 0D, _state.MethodAccountId, Nothing)
        Dim idx As Integer = If(preferred.HasValue, _balancing.FindIndex(Function(a) a.Id = preferred.Value), -1)
        If idx < 0 Then idx = _balancing.FindIndex(Function(a) a.Code = ExpenseRepository.AccountsPayableCode)
        cboAccount.SelectedIndex = Math.Max(0, idx)
        txtAmount.Text = Formatters.AmountInput(_state.BookedAmount)
        dtpDate.SetDate(ExpenseRules.DefaultAdjustmentDate(_state.ExpenseDate, _state.ClosedPeriodName.Length > 0, Date.Today))
        btnCreate.Enabled = True
        UpdatePlan()
        MarkClean()
        cboCategory.Focus()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private ReadOnly Property Kind As String
        Get
            Return KindValues(Math.Max(0, swKind.SelectedIndex))
        End Get
    End Property

    Private Sub OnKindChanged()
        Dim reclass As Boolean = Kind <> ExpenseRules.AdjustAmount
        Dim amount As Boolean = Kind <> ExpenseRules.AdjustReclassification
        cboCategory.Enabled = reclass
        txtAmount.Enabled = amount
        cboAccount.Enabled = amount
        ArrangeControls()
        UpdatePlan()
    End Sub

    ''' <summary>The request from the fields (also used for the preview).</summary>
    Private Function ReadInput() As ExpenseAdjustmentInput
        Dim catIndex As Integer = cboCategory.SelectedIndex - 1
        Dim amount As Decimal
        Dim hasAmount As Boolean = Formatters.TryParseAmount(txtAmount.Text, amount)
        Return New ExpenseAdjustmentInput With {
            .ExpenseId = _id,
            .AdjustmentType = Kind,
            .NewCategoryId = If(catIndex >= 0 AndAlso catIndex < _categories.Count, _categories(catIndex).Id, CType(Nothing, Integer?)),
            .NewAmount = If(hasAmount, amount, CType(Nothing, Decimal?)),
            .BalancingAccountId = If(cboAccount.SelectedIndex >= 0 AndAlso cboAccount.SelectedIndex < _balancing.Count,
                                     _balancing(cboAccount.SelectedIndex).Id, CType(Nothing, Integer?)),
            .EntryDate = dtpDate.Value,
            .Reason = txtReason.Text.Trim()}
    End Function

    Private Sub UpdatePlan()
        _plan = Nothing
        dgvPreview.Rows.Clear()
        If _state Is Nothing OrElse _options Is Nothing OrElse _loadError IsNot Nothing Then
            _planProblem = ""
            Invalidate()
            Return
        End If
        Try
            _plan = ExpenseRepository.PlanAdjustment(_state, ReadInput(), _options.Categories, _options.Accounts)
            For Each l In _plan.Lines
                dgvPreview.Rows.Add(l.AccountText, l.Description, l.Debit, l.Credit)
            Next
            dgvPreview.ClearSelection()
        Catch ex As ExpenseActionException
            _planProblem = ex.Message
        End Try
        Invalidate()
    End Sub

#End Region

#Region "Create"

    Private Async Sub Create()
        If _busy OrElse _loadError IsNot Nothing Then Return
        Dim input As ExpenseAdjustmentInput = ReadInput()
        If _plan Is Nothing Then
            ShowNotice(MessageKind.Warning, If(_planProblem.Length > 0, _planProblem, "Complete the adjustment first."))
            Return
        End If
        If input.Reason.Length = 0 Then
            txtReason.HasError = True
            txtReason.Focus()
            ShowNotice(MessageKind.Warning, "Type the reason for the adjustment (it goes to the audit trail).")
            Return
        End If
        _busy = True
        btnCreate.Enabled = False
        btnCancel.Enabled = False
        btnCreate.Text = "Creating…"
        UseWaitCursor = True
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Try
            _entryNo = Await Task.Run(Function() ExpenseRepository.CreateAdjustment(input))
        Catch ex As ActionRefusedException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Creating the adjustment failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        btnCreate.Text = "Create Draft Entry"
        btnCreate.Enabled = True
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
