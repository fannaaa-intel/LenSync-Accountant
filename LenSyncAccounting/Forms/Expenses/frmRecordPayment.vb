Imports MySql.Data.MySqlClient

''' <summary>
''' Record payment (Admin and Staff, Phase 7.5): one payment against a bill (partial payments allowed). The
''' payment starts pending; paid, balance, payables and cash-basis expenses change once the administrator approves it
''' (Payments tab of the details). Payments are never edited: a wrong one is voided by the administrator.
''' </summary>
Public Class frmRecordPayment
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 640
    Private Const Pad96 As Integer = 28
    Private Const FieldH96 As Integer = 40

    Private ReadOnly _id As Integer
    Private _detail As ExpenseDetail
    Private _methods As New List(Of LookupOption)
    Private _loadError As String
    Private _busy As Boolean
    Private _paymentNo As String

    Private ReadOnly lblCaption As New Label()
    Private ReadOnly lblTitle As New Label()
    Private ReadOnly lblSub As New Label()
    Private ReadOnly dtpDate As New RoundedDatePicker()
    Private ReadOnly txtAmount As New RoundedTextBox()
    Private ReadOnly cboMethod As New RoundedDropDown()
    Private ReadOnly txtReference As New RoundedTextBox()
    Private ReadOnly txtNotes As New RoundedTextBox()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly btnCancel As New RoundedButton()
    Private ReadOnly btnSave As New RoundedButton()
    Private ReadOnly labels As New Dictionary(Of Control, Label)
    Private ReadOnly tips As New ToolTip()
    Private _factsTop As Integer

    Public Event DataLoaded As EventHandler

    Public Sub New(expenseId As Integer)
        _id = expenseId
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        KeyPreview = True
        Text = "Record payment"

        lblCaption.Font = UiTheme.FontCaption
        lblCaption.ForeColor = UiTheme.DarkGold
        lblCaption.AutoSize = True
        lblCaption.Text = "PAYABLES  ·  PAYMENT AGAINST A BILL"
        lblTitle.Font = UiTheme.FontTitle
        lblTitle.ForeColor = UiTheme.TextPrimary
        lblTitle.AutoSize = True
        lblTitle.Text = "Record payment"
        lblSub.Font = UiTheme.FontBody
        lblSub.ForeColor = UiTheme.TextMuted
        lblSub.AutoEllipsis = True
        lblSub.Text = "Loading…"

        tips.SetToolTip(dtpDate, "The day the money was paid. Cash-basis expenses count on this date once the payment is approved.")
        txtAmount.TextAlign = HorizontalAlignment.Right
        txtAmount.MaxLength = 16
        txtAmount.PlaceholderText = "0.00"
        AddHandler txtAmount.TextChanged, Sub(s, e) txtAmount.HasError = False
        AddHandler txtAmount.Leave,
            Sub(s, e)
                Dim v As Decimal
                If Formatters.TryParseAmount(txtAmount.Text, v) Then txtAmount.Text = Formatters.AmountInput(v)
            End Sub
        cboMethod.Items = {"Loading…"}
        AddHandler cboMethod.SelectedIndexChanged, Sub(s, e) UpdateReferenceLabel()
        txtReference.MaxLength = ExpenseRules.MaxReferenceLength
        txtReference.PlaceholderText = "OR / bank / e-wallet reference"
        AddHandler txtReference.TextChanged, Sub(s, e) txtReference.HasError = False
        txtNotes.MaxLength = ExpenseRules.MaxPaymentNotesLength
        txtNotes.PlaceholderText = "Optional"

        ntcNotice.Visible = False
        btnCancel.Text = "Cancel"
        btnCancel.ButtonStyle = RoundedButtonStyle.Secondary
        btnCancel.DialogResult = DialogResult.Cancel
        CancelButton = btnCancel
        btnSave.Text = "Record Payment"
        btnSave.ButtonStyle = RoundedButtonStyle.Primary
        btnSave.Enabled = False
        AddHandler btnSave.Click, Sub(s, e) Save()

        Controls.AddRange(New Control() {lblCaption, lblTitle, lblSub})
        AddField("Payment date *", dtpDate)
        AddField("Amount paid *", txtAmount)
        AddField("Payment method *", cboMethod)
        AddField("Reference no.", txtReference)
        AddField("Notes", txtNotes)
        Controls.AddRange(New Control() {ntcNotice, btnCancel, btnSave})
        Dim order As Control() = {dtpDate, txtAmount, cboMethod, txtReference, txtNotes, btnCancel, btnSave}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        ArrangeControls()
        TrackInputs(dtpDate, txtAmount, cboMethod, txtReference, txtNotes)
        ResumeLayout(False)
    End Sub

    ''' <summary>Opens the dialog. Returns the new PAY- number, or Nothing when cancelled.</summary>
    Public Shared Function ShowFor(owner As IWin32Window, expenseId As Integer) As String
        Using dlg As New frmRecordPayment(expenseId)
            Return If(dlg.ShowDialog(owner) = DialogResult.OK, dlg._paymentNo, Nothing)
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
        Dim col As Integer = (inner - gap) \ 2
        Dim x2 As Integer = pad + col + gap
        Dim fh As Integer = Dpi(FieldH96)

        Dim y As Integer = Dpi(24)
        lblCaption.Location = New Point(pad, y)
        y += lblCaption.PreferredHeight + Dpi(2)
        lblTitle.Location = New Point(pad - Dpi(3), y)
        y += lblTitle.PreferredHeight
        lblSub.Bounds = New Rectangle(pad, y, inner, UiTheme.FontBody.Height + Dpi(4))
        y = lblSub.Bottom + Dpi(10)
        ' Bill facts (painted): total · approved paid · to approve · left to pay.
        _factsTop = y
        y += FactsHeight() + Dpi(14)

        Dim b As Integer = Place(dtpDate, pad, y, col, fh)
        Place(txtAmount, x2, y, inner - col - gap, fh)
        y = b + Dpi(12)
        b = Place(cboMethod, pad, y, col, fh)
        Place(txtReference, x2, y, inner - col - gap, fh)
        y = b + Dpi(12)
        y = Place(txtNotes, pad, y, inner, fh) + Dpi(18)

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

    Private Shared Function FactsHeight() As Integer
        Return UiTheme.FontSmall.Height + Dpi(4) + UiTheme.FontLabel.Height + Dpi(20)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, 0, 0, ClientSize.Width, Dpi(4))
        End Using
        If _detail Is Nothing Then Return
        Dim pad As Integer = Dpi(Pad96)
        Dim inner As Integer = ClientSize.Width - pad * 2
        Dim box As New Rectangle(pad, _factsTop, inner, FactsHeight())
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using path As Drawing2D.GraphicsPath = UiHelper.RoundedRect(box, Dpi(10)), br As New SolidBrush(UiTheme.PageBackground)
            g.FillPath(br, path)
        End Using
        g.SmoothingMode = Drawing2D.SmoothingMode.Default
        Dim facts As (String, String, Color)() = {
            ("Bill total", Formatters.Peso(_detail.TotalAmount), UiTheme.TextPrimary),
            ("Paid (approved)", Formatters.Peso(_detail.AmountPaid), UiTheme.Success),
            ("Pending", Formatters.Peso(_detail.PendingAmount), If(_detail.PendingAmount > 0D, UiTheme.DarkGold, UiTheme.TextMuted)),
            ("Left to pay", Formatters.Peso(_detail.OpenAmount), If(_detail.OpenAmount > 0D, UiTheme.Danger, UiTheme.Success))}
        Dim cw As Integer = inner \ facts.Length
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        For i As Integer = 0 To facts.Length - 1
            Dim x As Integer = box.X + i * cw + Dpi(14)
            TextRenderer.DrawText(g, facts(i).Item1, UiTheme.FontSmall, New Rectangle(x, box.Y + Dpi(10), cw - Dpi(18), UiTheme.FontSmall.Height),
                                  UiTheme.TextMuted, one)
            TextRenderer.DrawText(g, facts(i).Item2, UiTheme.FontLabel,
                                  New Rectangle(x, box.Y + Dpi(14) + UiTheme.FontSmall.Height, cw - Dpi(18), UiTheme.FontLabel.Height),
                                  facts(i).Item3, one)
        Next
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Dim id As Integer = _id
        Dim options As ExpenseFormOptions = Nothing
        Try
            Dim loaded = Await Task.Run(Function() Tuple.Create(ExpenseRepository.GetDetail(id), ExpenseRepository.LoadFormOptions()))
            _detail = loaded.Item1
            options = loaded.Item2
            If _detail Is Nothing Then
                _loadError = "This record no longer exists. Close this window and press F5."
            ElseIf _detail.IsDeleted Then
                _loadError = $"{_detail.TransactionNo} was deleted; payments can't be recorded against it."
            ElseIf _detail.IsDuplicate Then
                _loadError = $"{_detail.TransactionNo} is flagged as a likely duplicate. Record the payment against the real bill."
            ElseIf _detail.IsRejected Then
                _loadError = $"{_detail.TransactionNo} was rejected ({_detail.RejectionReason}). Correct it first; payments can be recorded once it is Pending again."
            ElseIf _detail.OpenAmount <= 0D Then
                _loadError = $"{_detail.TransactionNo} is fully paid: payments of {Formatters.Peso(_detail.AmountPaid + _detail.PendingAmount)} are recorded" &
                             If(_detail.PendingAmount > 0D, $" ({Formatters.Peso(_detail.PendingAmount)} still to approve in the Payments tab).", ".")
            End If
        Catch ex As MySqlException
            AppLog.Error("Record payment load failed.", ex)
            _loadError = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Record payment load failed.", ex)
            _loadError = "The form could not be loaded: " & ex.Message
        End Try
        If IsDisposed Then Return
        If _detail IsNot Nothing Then
            lblTitle.Text = "Record payment · " & _detail.TransactionNo
            Text = "Record payment for " & _detail.TransactionNo
            lblSub.Text = _detail.ExpenseName & If(_detail.SupplierName.Length > 0, "  ·  " & _detail.SupplierName, "") &
                          "  ·  dated " & _detail.ExpenseDate.ToString("MMM d, yyyy", Formatters.Culture)
        End If
        If _loadError IsNot Nothing Then
            ShowNotice(MessageKind.Warning, _loadError)
            RaiseEvent DataLoaded(Me, EventArgs.Empty)
            Return
        End If
        _methods = options.Methods
        cboMethod.Items = {"Choose…"}.Concat(_methods.Select(Function(m) m.Name)).ToArray()
        Dim last As Integer = If(_detail.MethodId.HasValue, _methods.FindIndex(Function(m) m.Id = _detail.MethodId.Value), -1)
        cboMethod.SelectedIndex = last + 1
        txtAmount.Text = Formatters.AmountInput(_detail.OpenAmount)
        dtpDate.SetDate(If(Date.Today < _detail.ExpenseDate, _detail.ExpenseDate, Date.Today))
        If Not _detail.IsVerified Then
            ShowNotice(MessageKind.Info, $"{_detail.TransactionNo} isn't approved yet. The payment is saved, but it counts only once both the bill and the payment are approved.")
        End If
        btnSave.Enabled = True
        UpdateReferenceLabel()
        MarkClean()
        txtAmount.Focus()
        txtAmount.SelectAll()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Function SelectedMethod() As LookupOption
        Dim i As Integer = cboMethod.SelectedIndex - 1
        Return If(i >= 0 AndAlso i < _methods.Count, _methods(i), Nothing)
    End Function

    Private Sub UpdateReferenceLabel()
        If Not labels.ContainsKey(txtReference) Then Return
        Dim m As LookupOption = SelectedMethod()
        labels(txtReference).Text = If(m IsNot Nothing AndAlso m.RequiresReference, "Reference no. *", "Reference no.")
    End Sub

#End Region

#Region "Save"

    Private Async Sub Save()
        If _busy OrElse _loadError IsNot Nothing OrElse _detail Is Nothing Then Return
        Dim amount As Decimal
        If Not Formatters.TryParseAmount(txtAmount.Text, amount) Then
            txtAmount.HasError = True
            txtAmount.Focus()
            ShowNotice(MessageKind.Warning, "Type the amount paid (for example 1,500.00).")
            Return
        End If
        Dim m As LookupOption = SelectedMethod()
        Dim input As New ExpensePaymentInput With {
            .ExpenseId = _id, .PaymentDate = dtpDate.Value.Date, .Amount = amount,
            .MethodId = If(m Is Nothing, CType(Nothing, Integer?), m.Id),
            .ReferenceNo = txtReference.Text.Trim(), .Notes = txtNotes.Text.Trim()}
        Dim problem As String = ExpenseRepository.ValidatePayment(input, m IsNot Nothing AndAlso m.RequiresReference, Date.Today)
        If problem Is Nothing AndAlso input.Amount > _detail.OpenAmount Then
            problem = $"Only {Formatters.Peso(_detail.OpenAmount)} is left to pay on {_detail.TransactionNo}. Type that amount or less."
        End If
        If problem Is Nothing AndAlso input.PaymentDate < _detail.ExpenseDate Then
            problem = $"The payment can't be dated before the bill ({_detail.ExpenseDate.ToString("MMM d, yyyy", Formatters.Culture)})."
        End If
        If problem IsNot Nothing Then
            If problem.Contains("amount") OrElse problem.Contains("left to pay") Then txtAmount.HasError = True
            If problem.Contains("reference") Then txtReference.HasError = True
            ShowNotice(MessageKind.Warning, problem)
            Return
        End If
        _busy = True
        btnSave.Enabled = False
        btnCancel.Enabled = False
        btnSave.Text = "Saving…"
        UseWaitCursor = True
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Try
            _paymentNo = Await Task.Run(Function() ExpenseRepository.RecordPayment(input))
        Catch ex As ActionRefusedException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Recording the payment failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        btnSave.Text = "Record Payment"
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
