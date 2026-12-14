Imports System.IO
Imports MySql.Data.MySqlClient

''' <summary>Tab the expense details dialog opens at.</summary>
Public Enum ExpenseDetailsTab
    Details
    Source
    Payments
    Adjustments
    History
End Enum

''' <summary>
''' View of one expense record (Expenses screen: Details, Purchase record / Receipt, Payments, Adjustments,
''' History): the full record in three columns, where it came from (the Inventory System's purchase record through
''' IntegrationService, or the operating expense's receipt), its payments (record: Admin and Staff; approve, reject,
''' void: administrator), its adjustments (journal entries) and its audit trail with the old → new values. Fixed-size
''' modal; everything loads off the UI thread. Changed is True after a payment action (the caller reloads).
''' </summary>
Public Class frmExpenseDetails
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 920
    Private Const Height96 As Integer = 620
    Private Const Pad96 As Integer = 28

    Private ReadOnly _id As Integer
    Private _detail As ExpenseDetail
    Private _purchase As InventoryPurchase
    Private _adjustments As List(Of ExpenseAdjustmentInfo)
    Private _history As List(Of AuditEntry)
    Private _payments As New List(Of ExpensePayment)
    Private _error As String
    Private _loading As Boolean = True
    Private _busy As Boolean
    Private _changed As Boolean

    Private ReadOnly swTabs As New SegmentedSwitch()
    Private ReadOnly fields As New DetailFieldColumns()
    Private ReadOnly pnlSource As New Panel()
    Private ReadOnly sourceFields As New DetailFieldColumns()
    Private ReadOnly btnOpenReceipt As New RoundedButton()
    Private ReadOnly pnlPayments As New Panel()
    Private ReadOnly dgvPayments As New ThemedGrid()
    Private ReadOnly lblPayments As New Label()
    Private ReadOnly btnRecord As New RoundedButton()
    Private ReadOnly btnApprovePay As New RoundedButton()   ' administrators only, like Reject and Void
    Private ReadOnly btnRejectPay As New RoundedButton()
    Private ReadOnly btnVoidPay As New RoundedButton()
    Private ReadOnly dgvAdjust As New ThemedGrid()
    Private ReadOnly pnlHistory As New Panel()
    Private ReadOnly dgvHistory As New ThemedGrid()
    Private ReadOnly txtChange As New TextBox()
    Private ReadOnly btnClose As New RoundedButton()

    Public Event DataLoaded As EventHandler

    Public Sub New(id As Integer, Optional startTab As ExpenseDetailsTab = ExpenseDetailsTab.Details)
        _id = id
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        ClientSize = New Size(UiHelper.Dpi(Width96), UiHelper.Dpi(Height96))
        Text = "Expense record"
        KeyPreview = True

        swTabs.Items = {"Details", "Source", "Payments", "Adjustments", "History"}
        swTabs.AccessibleName = "Section"
        swTabs.SelectedIndex = CInt(startTab)
        AddHandler swTabs.SelectedIndexChanged, Sub(s, e) ShowTab()

        fields.BackColor = UiTheme.White
        pnlSource.BackColor = UiTheme.White
        sourceFields.BackColor = UiTheme.White
        btnOpenReceipt.Text = "Open receipt"
        btnOpenReceipt.ButtonStyle = RoundedButtonStyle.Secondary
        btnOpenReceipt.Visible = False
        AddHandler btnOpenReceipt.Click, Sub(s, e) OpenReceipt()
        pnlSource.Controls.AddRange(New Control() {sourceFields, btnOpenReceipt})

        pnlPayments.BackColor = UiTheme.White
        dgvPayments.AccessibleName = "Payments"
        dgvPayments.EmptyText = "No payments recorded against this bill yet."
        dgvPayments.AddColumn("colNo", "Payment No.", 12, 96)
        dgvPayments.AddColumn("colDate", "Date", 11, 96, GetType(Date), "MMM d, yyyy")
        dgvPayments.AddColumn("colAmount", "Amount", 12, 100, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvPayments.AddColumn("colMethod", "Method", 11, 90)
        dgvPayments.AddColumn("colRef", "Reference", 12, 90)
        dgvPayments.AddColumn("colOrigin", "Origin", 15, 110)
        dgvPayments.AddColumn("colBy", "Recorded / approved by", 16, 120)
        dgvPayments.AddColumn("colState", "Status", 11, 90)
        AddHandler dgvPayments.CellPainting, AddressOf PillCellPainting
        AddHandler dgvPayments.CellFormatting, AddressOf PaymentFormatting
        AddHandler dgvPayments.SelectionChanged, Sub(s, e) UpdatePaymentButtons()
        lblPayments.Font = UiTheme.FontSmall
        lblPayments.ForeColor = UiTheme.TextMuted
        lblPayments.AutoEllipsis = True
        btnRecord.Text = "Record payment…"
        btnRecord.ButtonStyle = RoundedButtonStyle.Primary
        AddHandler btnRecord.Click, Sub(s, e) RecordPayment()
        btnApprovePay.Text = "Approve payment"
        btnApprovePay.ButtonStyle = RoundedButtonStyle.Secondary
        btnApprovePay.Visible = Session.IsAdmin
        AddHandler btnApprovePay.Click, Sub(s, e) ApprovePayment()
        btnRejectPay.Text = "Reject payment…"
        btnRejectPay.ButtonStyle = RoundedButtonStyle.Secondary
        btnRejectPay.Visible = Session.IsAdmin
        AddHandler btnRejectPay.Click, Sub(s, e) RejectPayment()
        btnVoidPay.Text = "Void payment…"
        btnVoidPay.ButtonStyle = RoundedButtonStyle.Danger
        btnVoidPay.Visible = Session.IsAdmin
        AddHandler btnVoidPay.Click, Sub(s, e) VoidPayment()
        pnlPayments.Controls.AddRange(New Control() {dgvPayments, lblPayments, btnRecord, btnApprovePay, btnRejectPay, btnVoidPay})

        dgvAdjust.AccessibleName = "Adjustments"
        dgvAdjust.EmptyText = "No adjustments. An administrator can correct an approved record with Adjust."
        dgvAdjust.AddColumn("colEntry", "Journal Entry", 12, 100)
        dgvAdjust.AddColumn("colDate", "Entry Date", 11, 96, GetType(Date), "MMM d, yyyy")
        dgvAdjust.AddColumn("colType", "Type", 13, 110)
        dgvAdjust.AddColumn("colChange", "Change", 34, 200)
        dgvAdjust.AddColumn("colBy", "Requested by", 13, 100)
        dgvAdjust.AddColumn("colState", "Status", 11, 96)
        AddHandler dgvAdjust.CellPainting, AddressOf PillCellPainting
        AddHandler dgvAdjust.SelectionChanged, Sub(s, e) dgvAdjust.Invalidate()

        pnlHistory.BackColor = UiTheme.White
        dgvHistory.AccessibleName = "History"
        dgvHistory.EmptyText = "No history recorded for this record yet."
        dgvHistory.AddColumn("colWhen", "When", 15, 130, GetType(DateTime), "MMM d, yyyy h:mm tt")
        dgvHistory.AddColumn("colUser", "User", 10, 80)
        dgvHistory.AddColumn("colAction", "Action", 11, 90)
        dgvHistory.AddColumn("colWhat", "Description", 40, 200)
        AddHandler dgvHistory.SelectionChanged, Sub(s, e) ShowChange()
        txtChange.Multiline = True
        txtChange.ReadOnly = True
        TextBoxScroller.Attach(txtChange)   ' slim themed bar
        txtChange.BorderStyle = BorderStyle.None
        txtChange.BackColor = UiTheme.PageBackground
        txtChange.ForeColor = UiTheme.TextPrimary
        txtChange.Font = UiTheme.FontSmall
        txtChange.AccessibleName = "Values before and after"
        pnlHistory.Controls.Add(dgvHistory)
        pnlHistory.Controls.Add(txtChange)

        btnClose.Text = "Close"
        btnClose.ButtonStyle = RoundedButtonStyle.Secondary
        btnClose.DialogResult = DialogResult.Cancel
        CancelButton = btnClose

        Controls.AddRange(New Control() {swTabs, fields, pnlSource, pnlPayments, dgvAdjust, pnlHistory, btnClose})
        ArrangeControls()
        ShowTab()
        ResumeLayout(False)
    End Sub

    ''' <summary>Shows the record. Returns True when a payment was recorded, approved or voided (reload the list).</summary>
    Public Shared Function ShowFor(owner As IWin32Window, id As Integer, Optional tab As ExpenseDetailsTab = ExpenseDetailsTab.Details) As Boolean
        Using dlg As New frmExpenseDetails(id, tab)
            dlg.ShowDialog(owner)
            Return dlg._changed
        End Using
    End Function

    Public ReadOnly Property Changed As Boolean
        Get
            Return _changed
        End Get
    End Property

    Public ReadOnly Property Detail As ExpenseDetail
        Get
            Return _detail
        End Get
    End Property

#Region "Layout and painting"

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
        swTabs.Bounds = New Rectangle(pad, y, Math.Max(swTabs.PreferredWidth(), Dpi(520)), Dpi(38))
        y = swTabs.Bottom + Dpi(16)
        Dim btnH As Integer = Dpi(40)
        Dim btnW As Integer = Dpi(110)
        btnClose.Bounds = New Rectangle(ClientSize.Width - pad - btnW, ClientSize.Height - Dpi(20) - btnH, btnW, btnH)
        Dim content As New Rectangle(pad, y, w, btnClose.Top - Dpi(16) - y)
        fields.Bounds = content
        pnlSource.Bounds = content
        dgvAdjust.Bounds = content
        pnlHistory.Bounds = content
        pnlPayments.Bounds = content
        Dim bh As Integer = Dpi(40)
        Dim bx As Integer = content.Width
        For Each b In New RoundedButton() {btnVoidPay, btnRejectPay, btnApprovePay, btnRecord}
            If b IsNot btnRecord AndAlso Not Session.IsAdmin Then Continue For
            Dim bw As Integer = TextRenderer.MeasureText(b.Text, b.Font).Width + Dpi(30)
            b.Bounds = New Rectangle(bx - bw, content.Height - bh, bw, bh)
            bx = b.Left - Dpi(8)
        Next
        dgvPayments.Bounds = New Rectangle(0, 0, content.Width, content.Height - bh - Dpi(14))
        lblPayments.Bounds = New Rectangle(0, content.Height - bh, Math.Max(0, bx - Dpi(8)), bh)
        sourceFields.Bounds = New Rectangle(0, 0, content.Width, content.Height - Dpi(52))
        btnOpenReceipt.Bounds = New Rectangle(0, content.Height - Dpi(40), Dpi(140), Dpi(40))
        Dim changeH As Integer = Dpi(96)
        dgvHistory.Bounds = New Rectangle(0, 0, content.Width, content.Height - changeH - Dpi(10))
        txtChange.Bounds = New Rectangle(0, dgvHistory.Bottom + Dpi(10), content.Width, changeH)
    End Sub

    Private Sub ShowTab()
        Dim tab As ExpenseDetailsTab = CType(Math.Max(0, swTabs.SelectedIndex), ExpenseDetailsTab)
        fields.Visible = tab = ExpenseDetailsTab.Details
        pnlSource.Visible = tab = ExpenseDetailsTab.Source
        pnlPayments.Visible = tab = ExpenseDetailsTab.Payments
        dgvAdjust.Visible = tab = ExpenseDetailsTab.Adjustments
        pnlHistory.Visible = tab = ExpenseDetailsTab.History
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
        Dim d As ExpenseDetail = _detail
        Dim caption As String = "EXPENSE RECORD" &
            If(d Is Nothing, "", If(d.IsOperating, "  ·  OPERATING EXPENSE", "  ·  FROM INVENTORY " & d.SourceRef))
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, pad, y, UiHelper.Dpi(1.6F))
        y += UiTheme.FontCaption.Height + Dpi(4)
        Dim title As String = If(d Is Nothing, If(_loading, "Loading…", "Record not available"), d.TransactionNo)
        TextRenderer.DrawText(g, title, UiTheme.FontTitle, New Point(pad - Dpi(2), y), UiTheme.TextPrimary, one)
        If d IsNot Nothing Then
            Dim x As Integer = pad + UiHelper.TextWidth(g, title, UiTheme.FontTitle) + Dpi(12)
            For Each pillText In New String() {d.ReviewText, d.StatusText}
                Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(pillText)
                Dim pw As Integer = UiHelper.TextWidth(g, pillText, UiTheme.FontLabel) + Dpi(22)
                Dim ph As Integer = Dpi(26)
                ThemedGrid.DrawPill(g, New Rectangle(x, y + (UiTheme.FontTitle.Height - ph) \ 2, pw, ph), pillText,
                                    UiTheme.FontLabel, colors.Item1, colors.Item2)
                x += pw + Dpi(8)
            Next
        End If
        y += UiTheme.FontTitle.Height + Dpi(2)
        Dim subtitle As String = If(d Is Nothing, If(_error, ""),
                                    $"{d.ExpenseName}  ·  {If(d.SupplierName.Length > 0, d.SupplierName & "  ·  ", "")}{d.CategoryName}  ·  {Formatters.Peso(d.TotalAmount)}")
        TextRenderer.DrawText(g, subtitle, UiTheme.FontBody, New Rectangle(pad, y, ClientSize.Width - pad * 2, UiTheme.FontBody.Height),
                              If(_error Is Nothing, UiTheme.TextMuted, UiTheme.Danger), one)
    End Sub

    Private Sub PillCellPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        If CType(sender, DataGridView).Columns(e.ColumnIndex).Name <> "colState" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(text)
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Dim id As Integer = _id
        Try
            Dim loaded = Await Task.Run(
                Function()
                    Dim d As ExpenseDetail = ExpenseRepository.GetDetail(id)
                    If d Is Nothing Then Return Tuple.Create(d, CType(Nothing, InventoryPurchase), New List(Of ExpenseAdjustmentInfo), New List(Of AuditEntry),
                                                             New List(Of ExpensePayment))
                    Dim p As InventoryPurchase = If(d.IsOperating, Nothing, IntegrationService.GetInventoryPurchase(d.SourceRef))
                    Return Tuple.Create(d, p, ExpenseRepository.GetAdjustments(id), ExpenseRepository.GetHistory(id), ExpenseRepository.GetPayments(id))
                End Function)
            _detail = loaded.Item1
            _purchase = loaded.Item2
            _adjustments = loaded.Item3
            _history = loaded.Item4
            _payments = loaded.Item5
            If _detail Is Nothing Then _error = "This record no longer exists. Close this window and press F5 on the Expenses screen."
        Catch ex As MySqlException
            AppLog.Error("Expense record load failed.", ex)
            _error = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Expense record load failed.", ex)
            _error = "The record could not be loaded: " & ex.Message
        End Try
        If IsDisposed Then Return
        _loading = False
        ShowData()
        Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowData()
        Dim d As ExpenseDetail = _detail
        If d Is Nothing Then
            fields.SetColumns(New List(Of List(Of DetailField)))
            sourceFields.SetColumns(New List(Of List(Of DetailField)))
            Return
        End If
        Text = "Expense record " & d.TransactionNo
        Dim live As Integer = _payments.Where(Function(p) Not p.IsVoided AndAlso Not p.IsRejected).Count()
        swTabs.Items = {"Details", If(d.IsOperating, "Receipt", "Purchase record"),
                        "Payments" & If(live > 0, $" ({live})", ""),
                        "Adjustments" & If(_adjustments.Count > 0, $" ({_adjustments.Count})", ""), "History"}
        swTabs.Width = Math.Max(swTabs.PreferredWidth(), Dpi(520))
        FillPayments()
        fields.SetColumns(BuildFields(d))
        sourceFields.SetColumns(If(d.IsOperating, BuildReceiptFields(d), BuildPurchaseFields(d, _purchase)))
        btnOpenReceipt.Visible = d.IsOperating AndAlso d.AttachmentPath.Length > 0
        btnOpenReceipt.Enabled = AttachmentService.Exists(d.AttachmentPath)

        dgvAdjust.Rows.Clear()
        For Each a In _adjustments
            dgvAdjust.Rows.Add(a.EntryNo, a.EntryDate, a.AdjustmentType, a.ChangeText & If(a.Reason.Length > 0, "  —  " & a.Reason, ""),
                               a.RequestedBy, a.StateText)
        Next

        dgvHistory.Rows.Clear()
        For Each h In If(_history, New List(Of AuditEntry))
            Dim i As Integer = dgvHistory.Rows.Add(h.CreatedAt, h.Username, h.Action, h.Description)
            dgvHistory.Rows(i).Tag = h
        Next
        If dgvHistory.Rows.Count > 0 Then
            dgvHistory.ClearSelection()
            Dim last As DataGridViewRow = dgvHistory.Rows(dgvHistory.Rows.Count - 1)
            dgvHistory.CurrentCell = last.Cells(0)
            last.Selected = True
        End If
        txtChange.Visible = dgvHistory.Rows.Count > 0
        ShowChange()
    End Sub

    Private Sub ShowChange()
        Dim h As AuditEntry = Nothing
        If dgvHistory.SelectedRows.Count > 0 Then h = TryCast(dgvHistory.SelectedRows(0).Tag, AuditEntry)
        If h Is Nothing Then
            txtChange.Text = ""
            Return
        End If
        Dim nl As String = Environment.NewLine
        txtChange.Text = $"  {h.Action} by {h.Username}, {h.CreatedAt.ToString("MMM d, yyyy h:mm:ss tt", Formatters.Culture)}" & nl &
                         "  Before:  " & If(String.IsNullOrEmpty(h.OldValues), "—", h.OldValues) & nl &
                         "  After:     " & If(String.IsNullOrEmpty(h.NewValues), "—", h.NewValues)
    End Sub

    Private Sub OpenReceipt()
        Dim full As String = AttachmentService.FullPath(_detail?.AttachmentPath)
        If full Is Nothing OrElse Not File.Exists(full) Then
            frmMessage.ShowWarning(Me, "Receipt", "The receipt file can't be found in the attachments folder (" & AttachmentService.Root & ").")
            Return
        End If
        Try
            Process.Start(New ProcessStartInfo(full) With {.UseShellExecute = True})
        Catch ex As Exception
            frmMessage.ShowWarning(Me, "Receipt", "The receipt could not be opened: " & ex.Message)
        End Try
    End Sub

    Private Shared Function DateText(d As Date?) As String
        Return If(d.HasValue, d.Value.ToString("MMM d, yyyy", Formatters.Culture), "—")
    End Function

    Private Shared Function WhenText(d As DateTime?) As String
        Return If(d.HasValue, d.Value.ToString("MMM d, yyyy h:mm tt", Formatters.Culture), "—")
    End Function

    Private Shared Function OrDash(s As String) As String
        Return If(String.IsNullOrWhiteSpace(s), "—", s)
    End Function

    Private Shared Function Num(v As Decimal) As String
        Return v.ToString("#,##0.##", Formatters.Culture)
    End Function

    Private Shared Function BuildFields(d As ExpenseDetail) As List(Of List(Of DetailField))
        Dim expense As New List(Of DetailField) From {
            DetailField.Heading("Expense"),
            New DetailField("Transaction ID", d.TransactionNo),
            New DetailField("Source", If(d.IsOperating, "Operating expense (entered here)", "Inventory System · " & d.SourceRef)),
            New DetailField(If(d.IsOperating, "Expense name", "Item"), d.ExpenseName, wrap:=True),
            New DetailField(If(d.IsOperating, "Paid to", "Supplier"), OrDash(d.SupplierName)),
            New DetailField(If(d.IsOperating, "Receipt / ref. no.", "Purchase ref. no."), OrDash(d.ReferenceNo)),
            New DetailField("Category", d.CategoryName),
            New DetailField("Ledger account", d.AccountName & " (" & d.AccountType & ")", wrap:=True)}
        If d.Description.Length > 0 Then expense.Add(New DetailField("Description", d.Description, wrap:=True))

        Dim overdue As Boolean = CreditTerms.IsOverdue(d.DueDate, d.Balance) AndAlso Not d.IsDeleted
        Dim payment As New List(Of DetailField) From {
            DetailField.Heading("Amount and payment"),
            New DetailField(If(d.IsOperating, "Expense date", "Purchase date"), DateText(d.ExpenseDate)),
            New DetailField("Credit terms", CreditTerms.LongText(d.TermsDays)),
            New DetailField("Due date", DateText(d.DueDate) & If(overdue, " (overdue)", ""), If(overdue, UiTheme.Danger, Nothing))}
        If Not d.IsOperating Then
            payment.Add(New DetailField("Quantity", Num(d.Quantity)))
            payment.Add(New DetailField("Unit price", Formatters.Peso(d.UnitPrice)))
        End If
        payment.Add(New DetailField("Total amount", Formatters.Peso(d.TotalAmount), UiTheme.Danger))
        payment.Add(New DetailField("Paid (approved)", Formatters.Peso(d.AmountPaid)))
        If d.PendingAmount > 0D Then payment.Add(New DetailField("Pending", Formatters.Peso(d.PendingAmount), UiTheme.DarkGold))
        payment.Add(New DetailField("Balance", Formatters.Peso(d.Balance), If(d.Balance > 0D, UiTheme.Danger, UiTheme.TextPrimary)))
        payment.Add(New DetailField("Payment status", d.StatusText))
        payment.Add(New DetailField("Last method", OrDash(d.MethodName)))
        If d.AssetNo.Length > 0 Then
            payment.Add(New DetailField("Fixed asset", d.AssetNo & " (capitalised: not an expense; depreciated instead)", UiTheme.DarkGold, wrap:=True))
        End If
        If d.PostedAdjustments > 0 OrElse d.DraftAdjustments > 0 Then
            payment.Add(DetailField.Heading("In the books now"))
            payment.Add(New DetailField("Category", d.EffectiveCategoryName))
            payment.Add(New DetailField("Amount", Formatters.Peso(d.EffectiveAmount)))
            If d.DraftAdjustments > 0 Then payment.Add(New DetailField("Waiting", "An adjustment waits to be posted", UiTheme.DarkGold, wrap:=True))
        End If

        Dim review As New List(Of DetailField) From {DetailField.Heading("Review")}
        Dim reviewColor As Color = If(d.IsDeleted, UiTheme.TextMuted, If(d.IsDuplicate OrElse d.IsRejected, UiTheme.Danger, If(d.IsVerified, UiTheme.Success, UiTheme.DarkGold)))
        review.Add(New DetailField("Review", d.ReviewText & If(d.IsVerified OrElse d.IsDuplicate OrElse d.IsDeleted, "", If(d.IsRejected, " (not in any total)", " (not in totals yet)")), reviewColor))
        If d.IsVerified Then
            review.Add(New DetailField("Approved by", OrDash(d.VerifiedBy)))
            review.Add(New DetailField("Approved on", WhenText(d.VerifiedAt)))
        End If
        If d.IsRejected Then
            review.Add(New DetailField("Reason", d.RejectionReason, UiTheme.Danger, wrap:=True) With {.MaxLines = 14})
            review.Add(New DetailField("Rejected by", OrDash(d.RejectedBy)))
            review.Add(New DetailField("Rejected on", WhenText(d.RejectedAt)))
        End If
        If d.IsDuplicate Then
            review.Add(New DetailField("Duplicate of", OrDash(d.DuplicateOfNo)))
            review.Add(New DetailField("Note", OrDash(d.DuplicateNote), wrap:=True))
        End If
        If d.IsDeleted Then
            review.Add(New DetailField("Deleted by", OrDash(d.DeletedBy)))
            review.Add(New DetailField("Deleted on", WhenText(d.DeletedAt)))
            review.Add(New DetailField("Reason", OrDash(d.DeleteReason), wrap:=True))
        End If
        review.Add(New DetailField(If(d.IsOperating, "Added by", "Imported by"), OrDash(d.CreatedBy)))
        review.Add(New DetailField(If(d.IsOperating, "Added on", "Imported on"), WhenText(d.CreatedAt)))
        If d.UpdatedBy.Length > 0 Then review.Add(New DetailField("Last change", d.UpdatedBy & ", " & WhenText(d.UpdatedAt), wrap:=True))
        If d.ClosedPeriodName.Length > 0 Then
            review.Add(New DetailField("Period", d.ClosedPeriodName & " (closed: read-only)", UiTheme.Danger, wrap:=True))
        End If
        If Not String.IsNullOrWhiteSpace(d.Notes) Then review.Add(New DetailField("Notes", d.Notes, wrap:=True))

        Return New List(Of List(Of DetailField)) From {expense, payment, review}
    End Function

    ''' <summary>"View Purchase Records": the purchase as the Inventory System has it now, next to what was imported.</summary>
    Private Shared Function BuildPurchaseFields(d As ExpenseDetail, p As InventoryPurchase) As List(Of List(Of DetailField))
        If p Is Nothing Then
            Return New List(Of List(Of DetailField)) From {
                New List(Of DetailField) From {
                    DetailField.Heading("Purchase record (Inventory System)"),
                    New DetailField("Source ref.", d.SourceRef),
                    New DetailField("Status", "The Inventory System no longer has this purchase.", UiTheme.Danger, wrap:=True)}}
        End If
        Dim same = Function(a As String, b As String) String.Equals(a, b, StringComparison.OrdinalIgnoreCase)
        Dim differs As New List(Of String)
        If p.TotalAmount <> d.TotalAmount Then differs.Add("total amount")
        If p.AmountPaid <> d.InitialPaid Then differs.Add("amount paid with the purchase")
        If p.PurchaseDate <> d.ExpenseDate Then differs.Add("date")
        If Not same(p.SupplierName, d.SupplierName) Then differs.Add("supplier")

        Dim left As New List(Of DetailField) From {
            DetailField.Heading("Purchase record (Inventory System)"),
            New DetailField("Source ref.", p.SourceRef),
            New DetailField("Purchase ref. no.", OrDash(p.PurchaseRefNo)),
            New DetailField("Supplier", OrDash(p.SupplierName)),
            New DetailField("Item", p.ItemDescription, wrap:=True),
            New DetailField("Category there", OrDash(p.CategoryName)),
            New DetailField("Purchase date", DateText(p.PurchaseDate)),
            New DetailField("Recorded", WhenText(p.RecordedAt))}
        Dim right As New List(Of DetailField) From {
            DetailField.Heading("Amounts there"),
            New DetailField("Quantity", Num(p.Quantity)),
            New DetailField("Unit price", Formatters.Peso(p.UnitPrice)),
            New DetailField("Total amount", Formatters.Peso(p.TotalAmount)),
            New DetailField("Amount paid", Formatters.Peso(p.AmountPaid)),
            New DetailField("Payment status", OrDash(p.PaymentStatus)),
            New DetailField("Method", OrDash(p.PaymentMethod)),
            New DetailField("Due date", DateText(p.DueDate))}
        Dim compare As New List(Of DetailField) From {DetailField.Heading("Compared with " & d.TransactionNo)}
        If differs.Count = 0 Then
            compare.Add(New DetailField("Match", "Same as imported", UiTheme.Success))
            compare.Add(New DetailField("Payments", "Inventory's amount paid is the first payment; later payments are recorded here (Payments tab).", wrap:=True))
        Else
            compare.Add(New DetailField("Changed there", String.Join(", ", differs), UiTheme.Danger, wrap:=True))
            compare.Add(New DetailField("What to do", "LenSync keeps the imported values. Correct the books with Adjust (administrator).", wrap:=True))
        End If
        Return New List(Of List(Of DetailField)) From {left, right, compare}
    End Function

    Private Shared Function BuildReceiptFields(d As ExpenseDetail) As List(Of List(Of DetailField))
        Dim receipt As New List(Of DetailField) From {
            DetailField.Heading("Receipt"),
            New DetailField("Receipt / ref. no.", OrDash(d.ReferenceNo)),
            New DetailField("Paid to", OrDash(d.SupplierName)),
            New DetailField("Method", OrDash(d.MethodName))}
        If d.AttachmentPath.Length = 0 Then
            receipt.Add(New DetailField("Attachment", "No receipt attached", UiTheme.TextMuted))
        Else
            receipt.Add(New DetailField("Attachment", Path.GetFileName(d.AttachmentPath)))
            receipt.Add(New DetailField("Stored in", AttachmentService.Root, wrap:=True))
            If Not AttachmentService.Exists(d.AttachmentPath) Then
                receipt.Add(New DetailField("Problem", "The file is missing from the attachments folder.", UiTheme.Danger, wrap:=True))
            End If
        End If
        Dim note As New List(Of DetailField) From {
            DetailField.Heading("About operating expenses"),
            New DetailField("Entered", "Here, with Add Operating Expense", wrap:=True),
            New DetailField("Counts", If(d.IsVerified, "In the totals (approved)", "After the administrator approves it"), wrap:=True),
            New DetailField("Corrections", If(d.IsVerified, "Adjust (administrator)", "Edit (whoever added it, or the administrator)"), wrap:=True)}
        Return New List(Of List(Of DetailField)) From {receipt, note}
    End Function

#End Region

#Region "Payments"

    Private Sub FillPayments()
        dgvPayments.Rows.Clear()
        For Each p In _payments
            Dim by As String = p.RecordedBy & If(p.IsVerified AndAlso p.VerifiedBy.Length > 0 AndAlso p.VerifiedBy <> p.RecordedBy, " / " & p.VerifiedBy, "")
            If p.IsRejected Then by = "Rejected by " & p.RejectedBy
            If p.IsVoided Then by = "Voided by " & p.VoidedBy
            Dim i As Integer = dgvPayments.Rows.Add(p.PaymentNo, p.PaymentDate, p.Amount, OrDash(p.MethodName), OrDash(p.ReferenceNo), p.OriginText,
                                                    OrDash(by), p.StateText)
            dgvPayments.Rows(i).Tag = p
            If p.IsRejected Then dgvPayments.Rows(i).Cells(7).ToolTipText = "Rejected: " & p.RejectionReason
            If p.IsVoided Then dgvPayments.Rows(i).Cells(7).ToolTipText = "Void: " & p.VoidReason
            If p.Notes.Length > 0 Then dgvPayments.Rows(i).Cells(0).ToolTipText = p.Notes
        Next
        dgvPayments.ClearSelection()
        Dim firstPending As DataGridViewRow = dgvPayments.Rows.Cast(Of DataGridViewRow)().FirstOrDefault(Function(r) CType(r.Tag, ExpensePayment).IsPending)
        If firstPending IsNot Nothing Then
            dgvPayments.CurrentCell = firstPending.Cells(0)
            firstPending.Selected = True
        End If
        Dim d As ExpenseDetail = _detail
        If d IsNot Nothing Then
            ' A rejected payment's reason is what whoever recorded it needs to see first.
            Dim rejected As ExpensePayment = _payments.LastOrDefault(Function(p) p.IsRejected AndAlso Not p.IsVoided)
            lblPayments.Text = If(rejected Is Nothing, "", $"{rejected.PaymentNo} rejected: {rejected.RejectionReason}  ·  ") & $"Paid (approved) {Formatters.Peso(d.AmountPaid)}  ·  pending {Formatters.Peso(d.PendingAmount)}  ·  " &
                               $"left to pay {Formatters.Peso(d.OpenAmount)}" &
                               If(d.IsVerified, "", "  ·  the bill isn't approved yet: nothing counts until it is")
        End If
        UpdatePaymentButtons()
    End Sub

    Private Function SelectedPayment() As ExpensePayment
        If dgvPayments.SelectedRows.Count = 0 Then Return Nothing
        Return TryCast(dgvPayments.SelectedRows(0).Tag, ExpensePayment)
    End Function

    Private Sub UpdatePaymentButtons()
        Dim p As ExpensePayment = SelectedPayment()
        Dim d As ExpenseDetail = _detail
        btnRecord.Enabled = Not _busy AndAlso d IsNot Nothing AndAlso d.CanRecordPayment
        btnApprovePay.Enabled = Not _busy AndAlso Session.IsAdmin AndAlso p IsNot Nothing AndAlso p.IsPending AndAlso
                                d IsNot Nothing AndAlso Not d.IsDeleted AndAlso Not d.IsDuplicate AndAlso Not d.IsRejected
        ' The payment that came with a Pending bill is decided with the bill.
        btnRejectPay.Enabled = btnApprovePay.Enabled AndAlso (d.IsVerified OrElse Not p.IsInitial)
        btnVoidPay.Enabled = Not _busy AndAlso Session.IsAdmin AndAlso p IsNot Nothing AndAlso p.CanVoid
    End Sub

    Private Sub PaymentFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= dgvPayments.Rows.Count Then Return
        Dim p As ExpensePayment = TryCast(dgvPayments.Rows(e.RowIndex).Tag, ExpensePayment)
        If p Is Nothing Then Return
        If p.IsVoided Then
            e.CellStyle.ForeColor = UiTheme.TextDisabled
        ElseIf p.IsRejected Then
            e.CellStyle.BackColor = UiTheme.RowDuplicate
        ElseIf Not p.IsVerified Then
            e.CellStyle.BackColor = UiTheme.RowUnverified
        End If
    End Sub

    Private Sub RecordPayment()
        If _detail Is Nothing OrElse _busy Then Return
        Dim no As String = frmRecordPayment.ShowFor(Me, _id)
        If no Is Nothing Then Return
        _changed = True
        ReloadAfterChange()
    End Sub

    Private Sub ApprovePayment()
        Dim p As ExpensePayment = SelectedPayment()
        If p Is Nothing OrElse Not p.IsPending OrElse Not Session.IsAdmin Then Return
        If Not frmMessage.Confirm(Me, "Approve payment",
                                  $"Approve {p.PaymentNo}: {Formatters.Peso(p.Amount)} paid {p.PaymentDate.ToString("MMM d, yyyy", Formatters.Culture)}" &
                                  If(p.MethodName.Length > 0, " by " & p.MethodName, "") & If(p.ReferenceNo.Length > 0, " (ref. " & p.ReferenceNo & ")", "") &
                                  "? Check it against the receipt first. Once approved it counts as paid.", "Approve", "Cancel") Then Return
        Dim id As Integer = p.Id
        RunPaymentAction("Approve payment",
            Function()
                Dim r As ExpenseActionResult = ExpenseRepository.ApprovePayments({id})
                If r.Refused.Count > 0 Then Throw New ExpenseActionException(r.Refused(0))
                Return Nothing
            End Function)
    End Sub

    Private Sub RejectPayment()
        Dim p As ExpensePayment = SelectedPayment()
        If p Is Nothing OrElse Not p.IsPending OrElse Not Session.IsAdmin Then Return
        Dim reason As String = frmTextPrompt.Ask(Me, "Expenses · " & p.PaymentNo, "Reject payment",
                                                 $"{p.PaymentNo} ({Formatters.Peso(p.Amount)}) will not count as paid. It is kept (Status: Rejected) with your reason, " &
                                                 "and this can't be undone: record the right payment instead.",
                                                 "Reason", "e.g. Amount doesn't match the receipt", "Reject", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim id As Integer = p.Id
        RunPaymentAction("Reject payment",
            Function()
                Dim r As ExpenseActionResult = ExpenseRepository.RejectPayments({id}, reason)
                If r.Refused.Count > 0 Then Throw New ExpenseActionException(r.Refused(0))
                Return Nothing
            End Function)
    End Sub

    Private Sub VoidPayment()
        Dim p As ExpensePayment = SelectedPayment()
        If p Is Nothing OrElse Not p.CanVoid OrElse Not Session.IsAdmin Then Return
        Dim reason As String = frmTextPrompt.Ask(Me, "Expenses · " & p.PaymentNo, "Void payment",
                                                 $"{p.PaymentNo} ({Formatters.Peso(p.Amount)}) stops counting as paid. It is kept (Status: Void) with your name and reason; " &
                                                 "payments are never deleted or edited. Record the right payment afterwards if needed.",
                                                 "Reason", "e.g. Recorded twice", "Void", required:=True, destructive:=True)
        If reason Is Nothing Then Return
        Dim id As Integer = p.Id
        RunPaymentAction("Void payment",
            Function()
                ExpenseRepository.VoidPayment(id, reason)
                Return Nothing
            End Function)
    End Sub

    Private Async Sub RunPaymentAction(title As String, work As Func(Of Object))
        If _busy Then Return
        _busy = True
        UpdatePaymentButtons()
        UseWaitCursor = True
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Try
            Await Task.Run(work)
        Catch ex As ActionRefusedException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error(title & " failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        If refused IsNot Nothing Then
            frmMessage.ShowWarning(Me, title, refused)
        ElseIf failure IsNot Nothing Then
            frmMessage.ShowError(Me, title, failure)
        Else
            _changed = True
        End If
        ReloadAfterChange()
    End Sub

    Private Async Sub ReloadAfterChange()
        Dim id As Integer = _id
        Try
            Dim loaded = Await Task.Run(Function() Tuple.Create(ExpenseRepository.GetDetail(id), ExpenseRepository.GetPayments(id), ExpenseRepository.GetHistory(id)))
            If IsDisposed Then Return
            _detail = loaded.Item1
            _payments = loaded.Item2
            _history = loaded.Item3
        Catch ex As MySqlException
            AppLog.Error("Expense record reload failed.", ex)
        End Try
        If IsDisposed Then Return
        ShowData()
        Invalidate()
    End Sub

#End Region

End Class
