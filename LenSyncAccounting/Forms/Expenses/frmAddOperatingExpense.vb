Imports System.IO
Imports MySql.Data.MySqlClient

''' <summary>
''' Add Operating Expense (Admin and Staff) and Edit (the administrator: any that isn't
''' approved yet; staff: only one they added, while it is Pending or Rejected).
''' Fields from SPEC.md: Expense ID (EXP- number, assigned when saved), name, category, description, amount,
''' expense date, credit terms in days (optional, shown as n/30), due date (date + terms, read-only; typed only when
''' the terms are blank), payment method, payment status, receipt / reference no. and a receipt
''' attachment (JPG, PNG or PDF up to 10 MB, copied into the attachments folder). Plus "Paid to" and the amount
''' paid for Partially Paid. Buttons: Cancel, Clear (Reset when editing), Save Expense.
''' New expenses start pending, like imports: they count in the totals once the administrator approves them.
''' Fixed-size modal; lists load and the save runs off the UI thread.
''' </summary>
Public Class frmAddOperatingExpense
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 820
    Private Const Pad96 As Integer = 28
    Private Const FieldH96 As Integer = 40
    Private Const ColGap96 As Integer = 16
    Private Const RowGap96 As Integer = 12
    Private Const DescriptionH96 As Integer = 92
    Private Const NotPaid As String = "— Not paid yet —"
    Private Const ChooseMethod As String = "Choose…"

    Private ReadOnly _editId As Integer?
    Private _options As ExpenseFormOptions
    Private _original As ExpenseDetail
    Private _categories As New List(Of ExpenseCategoryItem)
    Private _attachPath As String = ""          ' a newly picked file (full path on this PC)
    Private _removeAttachment As Boolean
    Private _busy As Boolean
    Private _loadError As String
    Private _savedNo As String
    Private _typedDue As Date?                   ' due date picked while there are no terms

    Private ReadOnly lblHeaderCaption As New Label()
    Private ReadOnly lblHeaderTitle As New Label()
    Private ReadOnly lblHeaderSub As New Label()
    Private ReadOnly txtId As New RoundedTextBox()
    Private ReadOnly dtpDate As New RoundedDatePicker()
    Private ReadOnly txtTerms As New RoundedTextBox()
    Private ReadOnly dtpDue As New RoundedDatePicker()
    Private ReadOnly txtName As New RoundedTextBox()
    Private ReadOnly cboCategory As New RoundedDropDown()
    Private ReadOnly txtAmount As New RoundedTextBox()
    Private ReadOnly cboStatus As New RoundedDropDown()
    Private ReadOnly cboMethod As New RoundedDropDown()
    Private ReadOnly txtPaid As New RoundedTextBox()
    Private ReadOnly txtRef As New RoundedTextBox()
    Private ReadOnly txtPayee As New RoundedTextBox()
    Private ReadOnly txtDescription As New RoundedTextBox()
    Private ReadOnly pnlReceipt As New RoundedPanel()
    Private ReadOnly btnAttach As New RoundedButton()
    Private ReadOnly btnRemove As New RoundedButton()
    Private ReadOnly btnOpen As New RoundedButton()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly btnCancel As New RoundedButton()
    Private ReadOnly btnClear As New RoundedButton()
    Private ReadOnly btnSave As New RoundedButton()
    Private ReadOnly labels As New Dictionary(Of Control, Label)
    Private ReadOnly tips As New ToolTip()

    ''' <summary>Raised when the lists (and the record, when editing) have loaded.</summary>
    Public Event DataLoaded As EventHandler

    Public Sub New(Optional editId As Integer? = Nothing)
        _editId = editId
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        KeyPreview = True
        Text = If(IsEdit, "Edit operating expense", "Add operating expense")

        lblHeaderCaption.Font = UiTheme.FontCaption
        lblHeaderCaption.ForeColor = UiTheme.DarkGold
        lblHeaderCaption.AutoSize = True
        lblHeaderCaption.Text = If(IsEdit, "EXPENSES  ·  EDIT RECORD", "EXPENSES  ·  OPERATING EXPENSE")
        lblHeaderTitle.Font = UiTheme.FontTitle
        lblHeaderTitle.ForeColor = UiTheme.TextPrimary
        lblHeaderTitle.AutoSize = True
        lblHeaderTitle.Text = If(IsEdit, "Edit Operating Expense", "Add Operating Expense")
        lblHeaderSub.Font = UiTheme.FontBody
        lblHeaderSub.ForeColor = UiTheme.TextMuted
        lblHeaderSub.AutoSize = False
        lblHeaderSub.AutoEllipsis = True
        lblHeaderSub.Text = If(IsEdit,
            "Only operating expenses that aren't approved yet can be edited. Old and new values go to the audit trail.",
            "Rent, utilities, salaries and other costs that aren't in the Inventory System. It counts in the totals once approved.")

        txtId.ReadOnly = True
        txtId.TabStop = False
        If Not IsEdit Then tips.SetToolTip(txtId.InnerTextBox, "The next number; it is assigned when the expense is saved.")
        txtId.Text = "Loading…"
        dtpDate.SetDate(Date.Today)
        dtpDue.AllowEmpty = True
        dtpDue.EmptyText = "No due date"
        dtpDue.SetDate(Date.Today, empty:=True)
        tips.SetToolTip(dtpDue, "Expense date + credit terms. Without terms, pick the date here (optional; the X or Delete removes it).")
        txtTerms.MaxLength = 6
        txtTerms.PlaceholderText = "e.g. 30"
        tips.SetToolTip(txtTerms.InnerTextBox, "Days to pay: 30 means n/30, 0 means due on receipt. Leave it empty when there are no terms.")
        AddHandler txtTerms.TextChanged, Sub(s, e) UpdateDueDate()
        AddHandler txtTerms.InnerTextBox.Enter, Sub(s, e) ShowTerms(editing:=True)
        AddHandler txtTerms.InnerTextBox.Leave, Sub(s, e) ShowTerms(editing:=False)
        AddHandler dtpDate.ValuePicked, Sub(s, e) UpdateDueDate()
        AddHandler dtpDue.ValuePicked, Sub(s, e) _typedDue = If(dtpDue.IsEmpty, CType(Nothing, Date?), dtpDue.Value)
        txtName.MaxLength = ExpenseRules.MaxNameLength
        txtName.PlaceholderText = "e.g. Electric bill - November"
        cboCategory.Items = {"Loading…"}
        txtAmount.PlaceholderText = "0.00"
        txtAmount.TextAlign = HorizontalAlignment.Right
        txtAmount.MaxLength = 16
        cboStatus.Items = ExpenseRules.Statuses
        cboStatus.SelectedIndex = 0
        cboMethod.Items = {ChooseMethod}
        cboMethod.SelectedIndex = 0
        txtPaid.TextAlign = HorizontalAlignment.Right
        txtPaid.MaxLength = 16
        txtRef.MaxLength = ExpenseRules.MaxReferenceLength
        txtRef.PlaceholderText = "OR / receipt / transfer ref."
        txtPayee.MaxLength = ExpenseRules.MaxPayeeLength
        txtPayee.PlaceholderText = "Optional (landlord, utility…)"
        txtDescription.Multiline = True
        txtDescription.MaxLength = ExpenseRules.MaxDescriptionLength
        txtDescription.PlaceholderText = "Additional details (optional)"

        AddHandler cboStatus.SelectedIndexChanged, Sub(s, e) OnStatusChanged()
        AddHandler txtAmount.TextChanged, Sub(s, e) OnAmountChanged()
        AddHandler txtAmount.Leave, Sub(s, e) TidyAmount(txtAmount)
        AddHandler txtPaid.Leave, Sub(s, e) TidyAmount(txtPaid)
        For Each c As Control In New Control() {txtName, txtTerms, txtAmount, txtPaid, txtRef, txtPayee}
            AddHandler c.TextChanged, Sub(s, e) CType(s, RoundedTextBox).HasError = False
        Next

        pnlReceipt.BackColor = UiTheme.PageBackground
        pnlReceipt.BorderColor = UiTheme.CardBorder
        pnlReceipt.Radius = UiTheme.RadiusInput
        AddHandler pnlReceipt.Paint, AddressOf PaintReceipt
        SetupButton(btnAttach, "Attach…", RoundedButtonStyle.Secondary)
        SetupButton(btnRemove, "Remove", RoundedButtonStyle.Ghost)
        SetupButton(btnOpen, "Open", RoundedButtonStyle.Ghost)
        tips.SetToolTip(btnAttach, $"Photo or scan of the receipt or proof of payment: JPG, PNG or PDF, up to {AttachmentService.MaxSizeText}")
        AddHandler btnAttach.Click, Sub(s, e) PickAttachment()
        AddHandler btnRemove.Click, Sub(s, e) RemoveAttachment()
        AddHandler btnOpen.Click, Sub(s, e) OpenAttachment()
        pnlReceipt.Controls.AddRange(New Control() {btnAttach, btnRemove, btnOpen})

        ntcNotice.Visible = False
        SetupButton(btnCancel, "Cancel", RoundedButtonStyle.Secondary)
        SetupButton(btnClear, If(IsEdit, "Reset", "Clear"), RoundedButtonStyle.Ghost)
        SetupButton(btnSave, If(IsEdit, "Save Changes", "Save Expense"), RoundedButtonStyle.Primary)
        tips.SetToolTip(btnClear, If(IsEdit, "Put back the saved values", "Remove everything entered"))
        AddHandler btnCancel.Click, Sub(s, e) CancelDialog()
        AddHandler btnClear.Click, Sub(s, e) ClearForm()
        AddHandler btnSave.Click, Sub(s, e) Save()
        btnSave.Enabled = False

        Controls.AddRange(New Control() {lblHeaderCaption, lblHeaderTitle, lblHeaderSub})
        AddField("Expense ID", txtId)
        AddField("Expense Date *", dtpDate)
        AddField("Credit Terms (days)", txtTerms)
        AddField("Due Date", dtpDue)
        AddField("Expense Name *", txtName)
        AddField("Expense Category *", cboCategory)
        AddField("Amount *", txtAmount)
        AddField("Payment Status *", cboStatus)
        AddField("Payment Method", cboMethod)
        AddField("Amount Paid", txtPaid)
        AddField("Receipt / Reference No.", txtRef)
        AddField("Paid To", txtPayee)
        AddField("Description", txtDescription)
        AddField("Receipt Attachment", pnlReceipt)
        Controls.AddRange(New Control() {ntcNotice, btnCancel, btnClear, btnSave})

        Dim order As Control() = {dtpDate, txtTerms, dtpDue, txtName, cboCategory, txtAmount, cboStatus, cboMethod, txtPaid, txtRef, txtPayee,
                                  txtDescription, btnAttach, btnRemove, btnOpen, btnCancel, btnClear, btnSave}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        ArrangeControls()
        OnStatusChanged()
        ResumeLayout(False)
    End Sub

    Private ReadOnly Property IsEdit As Boolean
        Get
            Return _editId.HasValue
        End Get
    End Property

    ''' <summary>Opens Add; returns the new EXP- number, or Nothing when cancelled.</summary>
    Public Shared Function ShowAdd(owner As IWin32Window) As String
        Using dlg As New frmAddOperatingExpense()
            Return If(dlg.ShowDialog(owner) = DialogResult.OK, dlg._savedNo, Nothing)
        End Using
    End Function

    ''' <summary>Opens Edit (administrators only); True when saved.</summary>
    Public Shared Function ShowEdit(owner As IWin32Window, id As Integer) As Boolean
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(owner, "Administrators only", "Only the administrator (owner) can edit expense records.")
            Return False
        End If
        Using dlg As New frmAddOperatingExpense(id)
            Return dlg.ShowDialog(owner) = DialogResult.OK
        End Using
    End Function

#Region "Build and layout"

    Private Sub SetupButton(b As RoundedButton, text As String, style As RoundedButtonStyle)
        b.Text = text
        b.ButtonStyle = style
        b.AccessibleName = text
    End Sub

    Private Sub AddField(caption As String, c As Control)
        Dim lbl As New Label With {.Text = caption, .Font = UiTheme.FontLabel, .ForeColor = UiTheme.TextPrimary, .AutoSize = True}
        c.AccessibleName = caption.TrimEnd(" "c, "*"c)
        labels(c) = lbl
        Controls.Add(lbl)
        Controls.Add(c)
    End Sub

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    ''' <summary>Places a label + control in a column span; returns the bottom.</summary>
    Private Function Place(c As Control, x As Integer, y As Integer, w As Integer, h As Integer) As Integer
        Dim lbl As Label = labels(c)
        lbl.Location = New Point(x, y)
        Dim top As Integer = y + lbl.PreferredHeight + Dpi(5)
        c.Bounds = New Rectangle(x, top, w, h)
        Return c.Bottom
    End Function

    Private Sub ArrangeControls()
        Dim pad As Integer = Dpi(Pad96)
        Dim w As Integer = Dpi(Width96)
        Dim inner As Integer = w - pad * 2
        Dim gap As Integer = Dpi(ColGap96)
        Dim col As Integer = (inner - gap * 2) \ 3
        Dim x1 As Integer = pad, x2 As Integer = pad + col + gap, x3 As Integer = pad + (col + gap) * 2
        Dim col3W As Integer = inner - (col + gap) * 2
        Dim fh As Integer = Dpi(FieldH96)

        Dim y As Integer = Dpi(4) + Dpi(20)
        lblHeaderCaption.Location = New Point(pad, y)
        y += lblHeaderCaption.PreferredHeight + Dpi(2)
        lblHeaderTitle.Location = New Point(pad - Dpi(3), y)
        y += lblHeaderTitle.PreferredHeight
        lblHeaderSub.Bounds = New Rectangle(pad, y, inner, UiTheme.FontBody.Height + Dpi(2))
        y = lblHeaderSub.Bottom + Dpi(18)

        Dim b As Integer
        Dim quarter As Integer = (inner - gap * 3) \ 4
        Dim step4 As Integer = quarter + gap
        b = Place(txtId, pad, y, quarter, fh) : Place(dtpDate, pad + step4, y, quarter, fh)
        Place(txtTerms, pad + step4 * 2, y, quarter, fh) : Place(dtpDue, pad + step4 * 3, y, inner - step4 * 3, fh)
        y = b + Dpi(RowGap96)
        b = Place(txtName, x1, y, col * 2 + gap, fh) : Place(cboCategory, x3, y, col3W, fh)
        y = b + Dpi(RowGap96)
        b = Place(txtAmount, x1, y, col, fh) : Place(cboStatus, x2, y, col, fh) : Place(cboMethod, x3, y, col3W, fh)
        y = b + Dpi(RowGap96)
        b = Place(txtPaid, x1, y, col, fh) : Place(txtRef, x2, y, col, fh) : Place(txtPayee, x3, y, col3W, fh)
        y = b + Dpi(RowGap96)
        b = Place(txtDescription, x1, y, col * 2 + gap, Dpi(DescriptionH96)) : Place(pnlReceipt, x3, y, col3W, Dpi(DescriptionH96))
        y = b + Dpi(16)

        ' Receipt box: text at the top (painted), buttons along the bottom.
        Dim bh As Integer = Dpi(32)
        Dim by As Integer = pnlReceipt.Height - Dpi(10) - bh
        Dim bx As Integer = Dpi(10)
        For Each btn In New RoundedButton() {btnAttach, btnOpen, btnRemove}
            If Not btn.Visible AndAlso btn IsNot btnAttach Then Continue For
            Dim bw As Integer = TextRenderer.MeasureText(btn.Text, btn.Font).Width + Dpi(24)
            btn.Bounds = New Rectangle(bx, by, bw, bh)
            bx += bw + Dpi(6)
        Next

        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(pad, y, inner, ntcNotice.PreferredHeightFor(inner))
            y = ntcNotice.Bottom + Dpi(14)
        End If

        Dim btnH As Integer = Dpi(40)
        Dim right As Integer = pad + inner
        For Each btn In New RoundedButton() {btnSave, btnClear, btnCancel}
            Dim bw As Integer = Math.Max(Dpi(104), TextRenderer.MeasureText(btn.Text, btn.Font).Width + Dpi(36))
            btn.Bounds = New Rectangle(right - bw, y, bw, btnH)
            right = btn.Left - Dpi(8)
        Next
        ClientSize = New Size(w, y + btnH + Dpi(22))
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Using b As New SolidBrush(UiTheme.Gold)
            e.Graphics.FillRectangle(b, 0, 0, ClientSize.Width, Dpi(4))
        End Using
        ' "* required" hint, left of the footer buttons.
        TextRenderer.DrawText(e.Graphics, "* required", UiTheme.FontSmall,
                              New Rectangle(Dpi(Pad96), btnCancel.Top, Dpi(200), btnCancel.Height), UiTheme.TextMuted,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine)
    End Sub

    ''' <summary>Receipt box text: the picked / saved file, or a hint.</summary>
    Private Sub PaintReceipt(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = Dpi(12)
        Dim w As Integer = pnlReceipt.Width - pad * 2
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.PathEllipsis
        Dim line1 As String, line2 As String
        Dim color1 As Color = UiTheme.TextPrimary
        If _attachPath.Length > 0 Then
            line1 = Path.GetFileName(_attachPath)
            line2 = "New · " & AttachmentService.SizeText(New FileInfo(_attachPath).Length) & " · copied when saved"
        ElseIf Not _removeAttachment AndAlso _original IsNot Nothing AndAlso _original.AttachmentPath.Length > 0 Then
            line1 = Path.GetFileName(_original.AttachmentPath)
            line2 = If(AttachmentService.Exists(_original.AttachmentPath), "Saved with this record", "File missing from the attachments folder")
            If Not AttachmentService.Exists(_original.AttachmentPath) Then color1 = UiTheme.Danger
        Else
            line1 = If(_removeAttachment, "Receipt will be removed", "No receipt attached")
            line2 = $"JPG, PNG or PDF, up to {AttachmentService.MaxSizeText}"
            color1 = UiTheme.TextMuted
        End If
        TextRenderer.DrawText(g, line1, UiTheme.FontBodyBold, New Rectangle(pad, Dpi(10), w, UiTheme.FontBodyBold.Height), color1, one)
        TextRenderer.DrawText(g, line2, UiTheme.FontSmall, New Rectangle(pad, Dpi(12) + UiTheme.FontBodyBold.Height, w, UiTheme.FontSmall.Height),
                              UiTheme.TextMuted, one)
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Dim editId As Integer? = _editId
        Try
            Dim loaded = Await Task.Run(
                Function()
                    Dim o As ExpenseFormOptions = ExpenseRepository.LoadFormOptions()
                    Dim d As ExpenseDetail = If(editId.HasValue, ExpenseRepository.GetDetail(editId.Value), Nothing)
                    Return Tuple.Create(o, d)
                End Function)
            _options = loaded.Item1
            _original = loaded.Item2
            If IsEdit Then
                If _original Is Nothing Then
                    _loadError = "This record no longer exists. Close this window and press F5."
                ElseIf Not Session.IsLoggedIn Then
                    _loadError = "You are not logged in."
                Else
                    _loadError = _original.EditBlockedReason(Session.IsAdmin, Session.CurrentUser.Id)
                End If
            End If
        Catch ex As MySqlException
            AppLog.Error("Operating expense form load failed.", ex)
            _loadError = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Operating expense form load failed.", ex)
            _loadError = "The form could not be loaded: " & ex.Message
        End Try
        If IsDisposed Then Return
        If _loadError IsNot Nothing Then
            ShowNotice(MessageKind.Error, _loadError)
            txtId.Text = If(_original?.TransactionNo, "—")
            RaiseEvent DataLoaded(Me, EventArgs.Empty)
            Return
        End If
        FillLists()
        If IsEdit Then ShowOriginal() Else ClearForm()
        btnSave.Enabled = True
        txtName.Focus()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub FillLists()
        Dim currentId As Integer = If(_original?.CategoryId, 0)
        _categories = _options.Categories.Where(
            Function(c) c.Id = currentId OrElse (c.IsActive AndAlso c.AppliesTo <> ExpenseRules.SourceInventory)).ToList()
        cboCategory.Items = {ChooseMethod}.Concat(_categories.Select(Function(c) c.Name)).ToArray()
        cboCategory.SelectedIndex = 0
        cboMethod.Items = {ChooseMethod}.Concat(_options.Methods.Select(Function(m) m.Name)).ToArray()
        cboMethod.SelectedIndex = 0
    End Sub

    Private Sub ShowOriginal()
        Dim d As ExpenseDetail = _original
        Text = "Edit operating expense " & d.TransactionNo
        lblHeaderTitle.Text = "Edit " & d.TransactionNo
        txtId.Text = d.TransactionNo
        dtpDate.SetDate(d.ExpenseDate)
        _typedDue = If(d.TermsDays.HasValue, CType(Nothing, Date?), d.DueDate)
        txtTerms.Text = TermsInput(d.TermsDays)
        UpdateDueDate()
        txtName.Text = d.ExpenseName
        cboCategory.SelectedIndex = 1 + _categories.FindIndex(Function(c) c.Id = d.CategoryId)
        txtAmount.Text = Formatters.AmountInput(d.TotalAmount)
        ' The payment fields show the payment entered with the bill (its initial payment, Phase 7.5).
        cboStatus.SelectedIndex = Math.Max(0, Array.IndexOf(ExpenseRules.Statuses, InitialStatus(d)))
        Dim m As Integer = If(d.InitialMethodId.HasValue, _options.Methods.FindIndex(Function(x) x.Id = d.InitialMethodId.Value), -1)
        cboMethod.SelectedIndex = If(m >= 0, m + 1, 0)
        txtPaid.Text = Formatters.AmountInput(d.InitialPaid)
        txtRef.Text = d.ReferenceNo
        txtPayee.Text = d.SupplierName
        txtDescription.Text = d.Description
        _attachPath = ""
        _removeAttachment = False
        OnStatusChanged()
        UpdateReceiptButtons()
        HideNotice()
        If d.IsRejected Then
            ShowNotice(MessageKind.Warning, $"Rejected by {d.RejectedBy}: {d.RejectionReason} Correct it and save: it goes back to Pending.")
        End If
        If d.LaterPayments > 0 Then
            ' Later payments exist: the payment fields stay as entered (payments are recorded / voided in the Payments tab).
            cboStatus.Enabled = False
            cboMethod.Enabled = False
            txtPaid.Enabled = False
            ShowNotice(MessageKind.Info, $"{d.TransactionNo} has payments recorded after it was entered, so the payment fields can't be changed here. " &
                                         "Use Payments (right-click the record) to record or void payments.")
        End If
    End Sub

    ''' <summary>Paid / Partially Paid / Unpaid from the payment entered with the bill.</summary>
    Private Shared Function InitialStatus(d As ExpenseDetail) As String
        Return ExpenseRules.StatusFor(d.TotalAmount, d.InitialPaid)
    End Function

#End Region

#Region "Field behaviour"

    Private ReadOnly Property SelectedStatus As String
        Get
            Return cboStatus.SelectedItem
        End Get
    End Property

    ''' <summary>Paid: amount paid = amount. Unpaid: nothing paid, no method. Partially Paid: type the amount paid.</summary>
    Private Sub OnStatusChanged()
        Dim status As String = SelectedStatus
        Dim unpaid As Boolean = status = ExpenseRules.StatusUnpaid
        txtPaid.Enabled = status = ExpenseRules.StatusPartial
        If unpaid Then
            cboMethod.Items = {NotPaid}.Concat(cboMethod.Items.Skip(1)).ToArray()
            cboMethod.SelectedIndex = 0
            cboMethod.Enabled = False
            txtPaid.Text = Formatters.AmountInput(0D)
        Else
            If cboMethod.Items.Length > 0 AndAlso cboMethod.Items(0) = NotPaid Then
                cboMethod.Items = {ChooseMethod}.Concat(cboMethod.Items.Skip(1)).ToArray()
            End If
            cboMethod.Enabled = True
            If status = ExpenseRules.StatusPaid Then
                OnAmountChanged()
            ElseIf _original Is Nothing OrElse InitialStatus(_original) <> ExpenseRules.StatusPartial Then
                txtPaid.Clear()
            End If
        End If
        labels(cboMethod).Text = If(unpaid, "Payment Method", "Payment Method *")
        labels(txtPaid).Text = If(status = ExpenseRules.StatusPartial, "Amount Paid *", "Amount Paid")
    End Sub

    ''' <summary>"n/30" ("n/0" = due on receipt), or "" when there are no terms.</summary>
    Private Shared Function TermsInput(days As Integer?) As String
        Return If(days.HasValue, "n/" & days.Value.ToString(Globalization.CultureInfo.InvariantCulture), "")
    End Function

    ''' <summary>While the box has the focus it shows the plain number ("30"); otherwise "n/30".</summary>
    Private Sub ShowTerms(editing As Boolean)
        Dim days As Integer? = Nothing
        If Not CreditTerms.TryParse(txtTerms.Text, days) OrElse Not days.HasValue Then Return
        txtTerms.Text = If(editing, days.Value.ToString(Globalization.CultureInfo.InvariantCulture), TermsInput(days))
        If editing Then txtTerms.InnerTextBox.SelectAll()
    End Sub

    ''' <summary>
    ''' Terms: due date = expense date + terms, read-only. No terms: the user picks it (or none). An edited record
    ''' whose date and terms are unchanged keeps its saved due date, as ExpenseRepository.UpdateOperating does.
    ''' </summary>
    Private Sub UpdateDueDate()
        Dim days As Integer? = Nothing
        Dim valid As Boolean = CreditTerms.TryParse(txtTerms.Text, days)
        Dim due As Date? = _typedDue
        If Not valid Then
            due = Nothing
        ElseIf days.HasValue Then
            due = CreditTerms.DueDate(dtpDate.Value, days.Value)
            If _original IsNot Nothing AndAlso _original.DueDate.HasValue AndAlso Nullable.Equals(_original.TermsDays, days) AndAlso
               _original.ExpenseDate = dtpDate.Value Then due = _original.DueDate
        End If
        dtpDue.Enabled = valid AndAlso Not days.HasValue
        dtpDue.AllowEmpty = dtpDue.Enabled
        dtpDue.SetDate(If(due, dtpDate.Value), empty:=Not due.HasValue)
    End Sub

    Private Sub OnAmountChanged()
        If SelectedStatus = ExpenseRules.StatusPaid Then
            Dim v As Decimal
            txtPaid.Text = If(Formatters.TryParseAmount(txtAmount.Text, v), Formatters.AmountInput(v), "")
        End If
    End Sub

    Private Shared Sub TidyAmount(box As RoundedTextBox)
        Dim v As Decimal
        If box.Enabled AndAlso Formatters.TryParseAmount(box.Text, v) Then box.Text = Formatters.AmountInput(v)
    End Sub

    Private Sub PickAttachment()
        Using ofd As New OpenFileDialog With {
            .Title = "Attach receipt or proof of payment",
            .Filter = AttachmentService.DialogFilter,
            .CheckFileExists = True,
            .Multiselect = False}
            If ofd.ShowDialog(Me) <> DialogResult.OK Then Return
            Dim why As String = AttachmentService.Problem(ofd.FileName)
            If why IsNot Nothing Then
                ShowNotice(MessageKind.Warning, why)
                Return
            End If
            _attachPath = ofd.FileName
            _removeAttachment = False
            HideNotice()
        End Using
        UpdateReceiptButtons()
    End Sub

    Private Sub RemoveAttachment()
        If _removeAttachment AndAlso _attachPath.Length = 0 Then
            _removeAttachment = False          ' Undo
        ElseIf _attachPath.Length > 0 Then
            _attachPath = ""
        ElseIf _original IsNot Nothing AndAlso _original.AttachmentPath.Length > 0 Then
            _removeAttachment = True
        End If
        UpdateReceiptButtons()
    End Sub

    Private Sub OpenAttachment()
        Dim full As String = If(_attachPath.Length > 0, _attachPath, AttachmentService.FullPath(_original?.AttachmentPath))
        If full Is Nothing OrElse Not File.Exists(full) Then
            ShowNotice(MessageKind.Warning, "The receipt file can't be found. Attach it again.")
            Return
        End If
        Try
            Process.Start(New ProcessStartInfo(full) With {.UseShellExecute = True})
        Catch ex As Exception
            ShowNotice(MessageKind.Warning, "The receipt could not be opened: " & ex.Message)
        End Try
    End Sub

    Private Sub UpdateReceiptButtons()
        Dim hasSaved As Boolean = Not _removeAttachment AndAlso _original IsNot Nothing AndAlso _original.AttachmentPath.Length > 0
        Dim hasAny As Boolean = _attachPath.Length > 0 OrElse hasSaved
        btnAttach.Text = If(hasAny, "Replace…", "Attach…")
        btnRemove.Visible = hasAny OrElse _removeAttachment
        btnRemove.Text = If(_removeAttachment AndAlso _attachPath.Length = 0, "Undo", "Remove")
        btnOpen.Visible = hasAny
        ArrangeControls()
        pnlReceipt.Invalidate()
    End Sub

    ''' <summary>Clear (Add): empty form, today's date. Reset (Edit): the saved values.</summary>
    Private Sub ClearForm()
        If IsEdit Then
            If _original IsNot Nothing Then ShowOriginal()
            Return
        End If
        txtId.Text = If(_options Is Nothing, "—", _options.NextNumber & "  (next no.)")
        dtpDate.SetDate(Date.Today)
        _typedDue = Nothing
        txtTerms.Clear()
        UpdateDueDate()
        txtName.Clear()
        cboCategory.SelectedIndex = 0
        txtAmount.Clear()
        cboStatus.SelectedIndex = 0
        OnStatusChanged()
        cboMethod.SelectedIndex = 0
        txtPaid.Clear()
        txtRef.Clear()
        txtPayee.Clear()
        txtDescription.Clear()
        _attachPath = ""
        _removeAttachment = False
        For Each t In New RoundedTextBox() {txtName, txtTerms, txtAmount, txtPaid, txtRef, txtPayee}
            t.HasError = False
        Next
        HideNotice()
        UpdateReceiptButtons()
        txtName.Focus()
    End Sub

    Private Function IsDirty() As Boolean
        If _options Is Nothing Then Return False
        If IsEdit Then Return True   ' cheap: confirm on Cancel only for Add with typed data
        Return txtName.Text.Trim().Length > 0 OrElse txtTerms.Text.Trim().Length > 0 OrElse txtAmount.Text.Trim().Length > 0 OrElse txtRef.Text.Trim().Length > 0 OrElse
               txtDescription.Text.Trim().Length > 0 OrElse _attachPath.Length > 0
    End Function

    Private Sub CancelDialog()
        If _busy Then Return
        If Not IsEdit AndAlso IsDirty() AndAlso
           Not frmMessage.Confirm(Me, "Discard this expense?", "Close without saving? What you typed will be lost.", "Discard", "Keep editing") Then Return
        DialogResult = DialogResult.Cancel
        Close()
    End Sub

#End Region

#Region "Save"

    ''' <summary>The input from the fields, or Nothing (with the problem shown) when a field can't be read.</summary>
    Private Function ReadInput() As OperatingExpenseInput
        Dim amount As Decimal, paid As Decimal
        Dim terms As Integer? = Nothing
        If Not CreditTerms.TryParse(txtTerms.Text, terms) Then Return Problem(txtTerms, ExpenseRepository.TermsProblem)
        If Not Formatters.TryParseAmount(txtAmount.Text, amount) OrElse amount <= 0D Then
            Return Problem(txtAmount, "Type the amount, for example 1,500.00.")
        End If
        If SelectedStatus = ExpenseRules.StatusPartial AndAlso Not Formatters.TryParseAmount(txtPaid.Text, paid) Then
            Return Problem(txtPaid, "Type how much has been paid so far.")
        End If
        Dim catIndex As Integer = cboCategory.SelectedIndex - 1
        Dim methodIndex As Integer = cboMethod.SelectedIndex - 1
        Dim input As New OperatingExpenseInput With {
            .ExpenseDate = dtpDate.Value,
            .TermsDays = terms,
            .DueDate = If(dtpDue.IsEmpty, CType(Nothing, Date?), dtpDue.Value),
            .ExpenseName = txtName.Text.Trim(),
            .CategoryId = If(catIndex >= 0 AndAlso catIndex < _categories.Count, _categories(catIndex).Id, 0),
            .Amount = amount,
            .AmountPaid = paid,
            .PaymentStatus = SelectedStatus,
            .MethodId = If(cboMethod.Enabled AndAlso methodIndex >= 0 AndAlso methodIndex < _options.Methods.Count,
                           _options.Methods(methodIndex).Id, CType(Nothing, Integer?)),
            .ReferenceNo = txtRef.Text.Trim(),
            .Payee = txtPayee.Text.Trim(),
            .Description = txtDescription.Text.Trim(),
            .NewAttachmentPath = _attachPath,
            .RemoveAttachment = _removeAttachment}
        Dim why As String = ExpenseRepository.Validate(input)
        If why IsNot Nothing Then
            Dim target As RoundedTextBox = Nothing
            If why.Contains("expense name") Then target = txtName
            If why.Contains("amount paid") Then target = txtPaid
            If why.Contains("reference no.") Then target = txtRef
            If why.Contains("Paid to") Then target = txtPayee
            Return Problem(target, why)
        End If
        Return input
    End Function

    Private Function Problem(box As RoundedTextBox, message As String) As OperatingExpenseInput
        If box IsNot Nothing Then
            box.HasError = True
            box.Focus()
        End If
        ShowNotice(MessageKind.Warning, message)
        Return Nothing
    End Function

    Private Async Sub Save()
        If _busy OrElse _options Is Nothing OrElse _loadError IsNot Nothing Then Return
        Dim input As OperatingExpenseInput = ReadInput()
        If input Is Nothing Then Return
        SetBusy(True)
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Dim editId As Integer? = _editId
        Try
            _savedNo = Await Task.Run(
                Function()
                    If editId.HasValue Then
                        ExpenseRepository.UpdateOperating(editId.Value, input)
                        Return CStr(Nothing)
                    End If
                    Return ExpenseRepository.AddOperating(input).Item2
                End Function)
        Catch ex As ActionRefusedException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Saving the operating expense failed.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As IOException
            AppLog.Error("Copying the receipt failed.", ex)
            failure = "The receipt could not be copied into the attachments folder: " & ex.Message
        Catch ex As UnauthorizedAccessException
            AppLog.Error("Copying the receipt failed.", ex)
            failure = "The attachments folder can't be written to: " & ex.Message
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If refused IsNot Nothing Then
            ShowNotice(MessageKind.Warning, refused)
        ElseIf failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
        Else
            If IsEdit Then _savedNo = _original.TransactionNo
            DialogResult = DialogResult.OK
            Close()
        End If
    End Sub

    Private Sub SetBusy(busy As Boolean)
        _busy = busy
        btnSave.Enabled = Not busy
        btnClear.Enabled = Not busy
        btnCancel.Enabled = Not busy
        btnSave.Text = If(busy, "Saving…", If(IsEdit, "Save Changes", "Save Expense"))
        UseWaitCursor = busy
    End Sub

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcNotice.ShowMessage(kind, message)
        ntcNotice.Visible = True
        ArrangeControls()
    End Sub

    Private Sub HideNotice()
        If Not ntcNotice.Visible Then Return
        ntcNotice.HideMessage()
        ntcNotice.Visible = False
        ArrangeControls()
    End Sub

#End Region

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.Escape
                CancelDialog()
                Return True
            Case Keys.Control Or Keys.S, Keys.Control Or Keys.Enter
                Save()
                Return True
        End Select
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _busy Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
