Imports System.Drawing.Drawing2D
Imports MySql.Data.MySqlClient

''' <summary>Tab the details dialog opens at.</summary>
Public Enum RevenueDetailsTab
    Details
    Invoice
    History
End Enum

''' <summary>
''' Read-only view of one income record (Income screen: Details, Invoice, History): the full record in three
''' columns (payment and customer, invoice, review), every payment of its invoice, and its audit trail with
''' the old → new values. Fixed-size modal centred on the main window; everything loads off the UI thread.
''' </summary>
Public Class frmRevenueDetails
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 900
    Private Const Height96 As Integer = 620
    Private Const Pad96 As Integer = 28

    Private ReadOnly _id As Integer
    Private _detail As RevenueDetail
    Private _invoiceRows As List(Of RevenueRow)
    Private _history As List(Of AuditEntry)
    Private _error As String
    Private _loading As Boolean = True

    Private ReadOnly swTabs As New SegmentedSwitch()
    Private ReadOnly fields As New FieldColumns()
    Private ReadOnly pnlInvoice As New Panel()
    Private ReadOnly dgvInvoice As New ThemedGrid()
    Private ReadOnly pnlHistory As New Panel()
    Private ReadOnly dgvHistory As New ThemedGrid()
    Private ReadOnly txtChange As New TextBox()
    Private ReadOnly btnClose As New RoundedButton()

    ''' <summary>Raised when the record has loaded (or failed to).</summary>
    Public Event DataLoaded As EventHandler

    Public Sub New(id As Integer, Optional startTab As RevenueDetailsTab = RevenueDetailsTab.Details)
        _id = id
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        ClientSize = New Size(UiHelper.Dpi(Width96), UiHelper.Dpi(Height96))
        Text = "Income record"
        KeyPreview = True

        swTabs.Items = {"Details", "Invoice", "History"}
        swTabs.AccessibleName = "Section"
        swTabs.SelectedIndex = CInt(startTab)
        AddHandler swTabs.SelectedIndexChanged, Sub(s, e) ShowTab()

        fields.BackColor = UiTheme.White

        pnlInvoice.BackColor = UiTheme.White
        AddHandler pnlInvoice.Paint, AddressOf PaintInvoiceSummary
        dgvInvoice.AccessibleName = "Payments of this invoice"
        dgvInvoice.AddColumn("colNo", "Transaction ID", 14, 100)
        dgvInvoice.AddColumn("colDate", "Payment Date", 14, 100, GetType(Date), "MMM d, yyyy")
        dgvInvoice.AddColumn("colMethod", "Method", 12, 80)
        dgvInvoice.AddColumn("colRef", "Source ref", 12, 80)
        dgvInvoice.AddColumn("colAmount", "Amount Paid", 14, 100, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)
        dgvInvoice.AddColumn("colReview", "Review", 14, 120)
        AddHandler dgvInvoice.CellPainting, AddressOf PillCellPainting
        AddHandler dgvInvoice.CellFormatting, AddressOf InvoiceCellFormatting
        pnlInvoice.Controls.Add(dgvInvoice)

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
        txtChange.ScrollBars = ScrollBars.Vertical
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

        Controls.AddRange(New Control() {swTabs, fields, pnlInvoice, pnlHistory, btnClose})
        ArrangeControls()
        ShowTab()
        ResumeLayout(False)
    End Sub

    ''' <summary>Opens the dialog for a record at the given tab.</summary>
    Public Shared Sub ShowFor(owner As IWin32Window, id As Integer, tab As RevenueDetailsTab)
        Using dlg As New frmRevenueDetails(id, tab)
            dlg.ShowDialog(owner)
        End Using
    End Sub

    Public ReadOnly Property Detail As RevenueDetail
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
        swTabs.Bounds = New Rectangle(pad, y, Math.Max(swTabs.PreferredWidth(), Dpi(300)), Dpi(38))
        y = swTabs.Bottom + Dpi(16)
        Dim btnH As Integer = Dpi(40)
        Dim btnW As Integer = Dpi(110)
        btnClose.Bounds = New Rectangle(ClientSize.Width - pad - btnW, ClientSize.Height - Dpi(20) - btnH, btnW, btnH)
        Dim content As New Rectangle(pad, y, w, btnClose.Top - Dpi(16) - y)
        fields.Bounds = content
        pnlInvoice.Bounds = content
        pnlHistory.Bounds = content

        Dim summaryH As Integer = Dpi(64)
        dgvInvoice.Bounds = New Rectangle(0, summaryH + Dpi(12), content.Width, content.Height - summaryH - Dpi(12))
        Dim changeH As Integer = Dpi(96)
        dgvHistory.Bounds = New Rectangle(0, 0, content.Width, content.Height - changeH - Dpi(10))
        txtChange.Bounds = New Rectangle(0, dgvHistory.Bottom + Dpi(10), content.Width, changeH)
    End Sub

    Private Sub ShowTab()
        Dim tab As RevenueDetailsTab = CType(Math.Max(0, swTabs.SelectedIndex), RevenueDetailsTab)
        fields.Visible = tab = RevenueDetailsTab.Details
        pnlInvoice.Visible = tab = RevenueDetailsTab.Invoice
        pnlHistory.Visible = tab = RevenueDetailsTab.History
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
        Dim d As RevenueDetail = _detail
        Dim caption As String = "INCOME RECORD" & If(d Is Nothing, "", "  ·  FROM " & d.SourceSystem.ToUpperInvariant() & " " & d.SourceRef)
        UiHelper.DrawSpaced(g, caption, UiTheme.FontCaption, UiTheme.DarkGold, pad, y, UiHelper.Dpi(1.6F))
        y += UiTheme.FontCaption.Height + Dpi(4)
        Dim title As String = If(d Is Nothing, If(_loading, "Loading…", "Record not available"), d.TransactionNo)
        TextRenderer.DrawText(g, title, UiTheme.FontTitle, New Point(pad - Dpi(2), y), UiTheme.TextPrimary, one)
        If d IsNot Nothing Then
            Dim tw As Integer = UiHelper.TextWidth(g, title, UiTheme.FontTitle)
            Dim pillText As String = d.ReviewText
            Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(pillText)
            Dim pw As Integer = UiHelper.TextWidth(g, pillText, UiTheme.FontLabel) + Dpi(22)
            Dim ph As Integer = Dpi(26)
            ThemedGrid.DrawPill(g, New Rectangle(pad + tw + Dpi(12), y + (UiTheme.FontTitle.Height - ph) \ 2, pw, ph), pillText,
                                UiTheme.FontLabel, colors.Item1, colors.Item2)
        End If
        y += UiTheme.FontTitle.Height + Dpi(2)
        Dim subtitle As String = If(d Is Nothing, If(_error, ""),
                                    $"{d.InvoiceNo}  ·  {d.CustomerName}  ·  {If(String.IsNullOrEmpty(d.PackageName), d.ServiceName, d.ServiceName & " · " & d.PackageName)}")
        TextRenderer.DrawText(g, subtitle, UiTheme.FontBody, New Rectangle(pad, y, ClientSize.Width - pad * 2, UiTheme.FontBody.Height),
                              If(_error Is Nothing, UiTheme.TextMuted, UiTheme.Danger), one)
    End Sub

    ''' <summary>Invoice tab: total, paid, balance and status above the payments.</summary>
    Private Sub PaintInvoiceSummary(sender As Object, e As PaintEventArgs)
        Dim d As RevenueDetail = _detail
        If d Is Nothing Then Return
        Dim g As Graphics = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim h As Integer = Dpi(64)
        Using path = UiHelper.RoundedRect(New RectangleF(0, 0, pnlInvoice.Width - 1, h - 1), UiHelper.Dpi(12.0F))
            Using b As New SolidBrush(UiTheme.PageBackground)
                g.FillPath(b, path)
            End Using
        End Using
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim items As Tuple(Of String, String, Color)() = {
            Tuple.Create("Invoice", d.InvoiceNo & "  ·  " & d.InvoiceDate.ToString("MMM d, yyyy", Formatters.Culture), UiTheme.TextPrimary),
            Tuple.Create("Total", Formatters.Peso(d.InvoiceTotal), UiTheme.TextPrimary),
            Tuple.Create("Paid", Formatters.Peso(d.InvoicePaid), UiTheme.Success),
            Tuple.Create("Balance", Formatters.Peso(d.InvoiceBalance), If(d.InvoiceBalance > 0D, UiTheme.Danger, UiTheme.TextMuted))}
        Dim widths As Single() = {0.34F, 0.18F, 0.18F, 0.16F}
        Dim x As Integer = Dpi(16)
        Dim labelY As Integer = Dpi(12)
        Dim valueY As Integer = labelY + UiTheme.FontSmall.Height + Dpi(3)
        For i As Integer = 0 To items.Length - 1
            Dim w As Integer = CInt(pnlInvoice.Width * widths(i))
            TextRenderer.DrawText(g, items(i).Item1, UiTheme.FontSmall, New Rectangle(x, labelY, w, UiTheme.FontSmall.Height), UiTheme.TextMuted, one)
            TextRenderer.DrawText(g, items(i).Item2, UiTheme.FontBodyBold, New Rectangle(x, valueY, w - Dpi(8), UiTheme.FontBodyBold.Height),
                                  items(i).Item3, one)
            x += w
        Next
        Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(d.InvoiceStatus)
        Dim pw As Integer = UiHelper.TextWidth(g, d.InvoiceStatus, UiTheme.FontSmall) + Dpi(20)
        ThemedGrid.DrawPill(g, New Rectangle(x, (h - Dpi(24)) \ 2, pw, Dpi(24)), d.InvoiceStatus, UiTheme.FontSmall, colors.Item1, colors.Item2)
    End Sub

    Private Sub PillCellPainting(sender As Object, e As DataGridViewCellPaintingEventArgs)
        If e.RowIndex < 0 OrElse e.ColumnIndex < 0 Then Return
        If dgvInvoice.Columns(e.ColumnIndex).Name <> "colReview" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color) = ThemedGrid.PillColors(text)
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

    Private Sub InvoiceCellFormatting(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 Then Return
        Dim r As RevenueRow = TryCast(dgvInvoice.Rows(e.RowIndex).Tag, RevenueRow)
        If r Is Nothing Then Return
        If r.Id = _id Then e.CellStyle.Font = UiTheme.FontBodyBold
        If r.IsDeleted Then e.CellStyle.ForeColor = UiTheme.TextDisabled
        If dgvInvoice.Columns(e.ColumnIndex).Name = "colDate" AndAlso (e.Value Is Nothing OrElse IsDBNull(e.Value)) Then
            e.Value = "— not paid"
            e.FormattingApplied = True
        End If
    End Sub

#End Region

#Region "Loading"

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Dim id As Integer = _id
        Try
            Dim loaded = Await Task.Run(
                Function()
                    Dim d As RevenueDetail = RevenueRepository.GetDetail(id)
                    If d Is Nothing Then Return Tuple.Create(d, New List(Of RevenueRow), New List(Of AuditEntry))
                    Dim rows As List(Of RevenueRow) = RevenueRepository.LoadRows(New RevenueFilter With {.InvoiceNo = d.InvoiceNo})
                    Return Tuple.Create(d, rows, RevenueRepository.GetHistory(id))
                End Function)
            _detail = loaded.Item1
            _invoiceRows = loaded.Item2
            _history = loaded.Item3
            If _detail Is Nothing Then _error = "This record no longer exists. Close this window and press F5 on the Income screen."
        Catch ex As MySqlException
            AppLog.Error("Income record load failed.", ex)
            _error = Db.FriendlyMessage(ex)
        Catch ex As Exception
            AppLog.Error("Income record load failed.", ex)
            _error = "The record could not be loaded: " & ex.Message
        End Try
        If IsDisposed Then Return
        _loading = False
        ShowData()
        Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub ShowData()
        Dim d As RevenueDetail = _detail
        If d Is Nothing Then
            fields.SetColumns(New List(Of List(Of Field)))
            Return
        End If
        Text = "Income record " & d.TransactionNo
        fields.SetColumns(BuildFields(d))

        dgvInvoice.Rows.Clear()
        For Each r In If(_invoiceRows, New List(Of RevenueRow))
            Dim i As Integer = dgvInvoice.Rows.Add(r.TransactionNo, If(r.PaymentDate.HasValue, CObj(r.PaymentDate.Value), Nothing),
                                                   If(r.MethodName.Length > 0, r.MethodName, "—"),
                                                   If(r.SourceRef.Length > 0, r.SourceRef, "—"), r.AmountPaid, r.ReviewText)
            dgvInvoice.Rows(i).Tag = r
            If r.Id = _id Then dgvInvoice.Rows(i).Selected = True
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
        txtChange.Visible = dgvHistory.Rows.Count > 0   ' empty: the grid itself says so
        ShowChange()
        pnlInvoice.Invalidate()
    End Sub

    ''' <summary>History: the selected entry's values before and after.</summary>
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

    Private Shared Function DateText(d As Date?) As String
        Return If(d.HasValue, d.Value.ToString("MMM d, yyyy", Formatters.Culture), "—")
    End Function

    Private Shared Function WhenText(d As DateTime?) As String
        Return If(d.HasValue, d.Value.ToString("MMM d, yyyy h:mm tt", Formatters.Culture), "—")
    End Function

    Private Shared Function OrDash(s As String) As String
        Return If(String.IsNullOrWhiteSpace(s), "—", s)
    End Function

    Private Shared Function BuildFields(d As RevenueDetail) As List(Of List(Of Field))
        Dim payment As New List(Of Field) From {
            Field.Heading("Payment"),
            New Field("Transaction ID", d.TransactionNo),
            New Field("Payment date", If(d.PaymentDate.HasValue, DateText(d.PaymentDate), "— nothing paid")),
            New Field("Method", OrDash(d.MethodName)),
            New Field("Reference no.", OrDash(d.ReferenceNo)),
            New Field("Amount paid", Formatters.Peso(d.AmountPaid), UiTheme.Success),
            New Field("Balance after", Formatters.Peso(d.BalanceAfter)),
            New Field("Billing status", OrDash(d.PaymentStatus)),
            Field.Heading("Customer"),
            New Field("Name", d.CustomerName),
            New Field("Contact no.", OrDash(d.CustomerContact)),
            New Field("Email", OrDash(d.CustomerEmail))}

        Dim invoice As New List(Of Field) From {
            Field.Heading("Invoice"),
            New Field("Invoice no.", d.InvoiceNo),
            New Field("Invoice date", DateText(d.InvoiceDate)),
            New Field("Service", d.ServiceName),
            New Field("Package", OrDash(d.PackageName)),
            New Field("Category", d.CategoryName),
            New Field("Invoice total", Formatters.Peso(d.InvoiceTotal)),
            New Field("Paid so far", Formatters.Peso(d.InvoicePaid)),
            New Field("Balance", Formatters.Peso(d.InvoiceBalance), If(d.InvoiceBalance > 0D, UiTheme.Danger, UiTheme.TextPrimary)),
            New Field("Status", d.InvoiceStatus)}

        Dim review As New List(Of Field) From {Field.Heading("Review")}
        Dim reviewColor As Color = If(d.IsDeleted, UiTheme.TextMuted, If(d.IsDuplicate, UiTheme.Danger, If(d.IsVerified, UiTheme.Success, UiTheme.DarkGold)))
        review.Add(New Field("Review", d.ReviewText &
                             If(d.IsVerified OrElse d.IsDuplicate OrElse d.IsDeleted, "", " (not in totals yet)"), reviewColor))
        If d.IsVerified Then
            review.Add(New Field("Verified by", OrDash(d.VerifiedBy)))
            review.Add(New Field("Verified on", WhenText(d.VerifiedAt)))
        End If
        If d.IsDuplicate Then
            review.Add(New Field("Duplicate of", OrDash(d.DuplicateOfNo)))
            review.Add(New Field("Note", OrDash(d.DuplicateNote), wrap:=True))
        End If
        If d.IsDeleted Then
            review.Add(New Field("Resolved by", OrDash(d.DeletedBy)))
            review.Add(New Field("Resolved on", WhenText(d.DeletedAt)))
            review.Add(New Field("Reason", OrDash(d.DeleteReason), wrap:=True))
        End If
        review.Add(New Field("Imported by", OrDash(d.ImportedBy)))
        review.Add(New Field("Imported on", WhenText(d.ImportedAt)))
        If d.ClosedPeriodName.Length > 0 Then
            review.Add(New Field("Period", d.ClosedPeriodName & " (closed: read-only)", UiTheme.Danger, wrap:=True))
        End If
        If Not String.IsNullOrWhiteSpace(d.Notes) Then review.Add(New Field("Notes", d.Notes, wrap:=True))

        Return New List(Of List(Of Field)) From {payment, invoice, review}
    End Function

#End Region

    ''' <summary>One label / value line (or a section heading) of the Details tab.</summary>
    Private NotInheritable Class Field
        Public ReadOnly Label As String
        Public ReadOnly Value As String
        Public ReadOnly Color As Color
        Public ReadOnly IsHeading As Boolean
        Public ReadOnly Wrap As Boolean

        Public Sub New(label As String, value As String, Optional color As Color = Nothing, Optional wrap As Boolean = False,
                       Optional isHeading As Boolean = False)
            Me.Label = label
            Me.Value = If(value, "")
            Me.Color = If(color.IsEmpty, UiTheme.TextPrimary, color)
            Me.Wrap = wrap
            Me.IsHeading = isHeading
        End Sub

        Public Shared Function Heading(text As String) As Field
            Return New Field(text, "", isHeading:=True)
        End Function
    End Class

    ''' <summary>Details tab: columns of fields, each with gold-underlined section headings.</summary>
    Private NotInheritable Class FieldColumns
        Inherits Control

        Private _columns As New List(Of List(Of Field))

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                     ControlStyles.ResizeRedraw, True)
            SetStyle(ControlStyles.Selectable, False)
        End Sub

        Public Sub SetColumns(columns As List(Of List(Of Field)))
            _columns = columns
            AccessibleDescription = String.Join("; ", columns.SelectMany(Function(c) c).Where(Function(f) Not f.IsHeading).
                                                Select(Function(f) f.Label & ": " & f.Value))
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.Clear(BackColor)
            If _columns.Count = 0 Then Return
            Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
            Const wrapFlags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.WordBreak Or TextFormatFlags.EndEllipsis
            Dim gap As Integer = UiHelper.Dpi(28)
            Dim colW As Integer = (Width - gap * (_columns.Count - 1)) \ _columns.Count
            Dim labelW As Integer = UiHelper.Dpi(104)
            Dim lineH As Integer = UiTheme.FontBody.Height
            For c As Integer = 0 To _columns.Count - 1
                Dim x As Integer = c * (colW + gap)
                Dim y As Integer = 0
                For Each f In _columns(c)
                    If f.IsHeading Then
                        If y > 0 Then y += UiHelper.Dpi(12)
                        TextRenderer.DrawText(g, f.Label.ToUpperInvariant(), UiTheme.FontCaption, New Rectangle(x, y, colW, UiTheme.FontCaption.Height),
                                              UiTheme.DarkGold, one)
                        y += UiTheme.FontCaption.Height + UiHelper.Dpi(4)
                        Using p As New Pen(UiTheme.LightGoldBorder, 1.0F)
                            g.DrawLine(p, x, y, x + colW, y)
                        End Using
                        y += UiHelper.Dpi(8)
                        Continue For
                    End If
                    Dim valueW As Integer = Math.Max(10, colW - labelW)
                    Dim h As Integer = lineH
                    If f.Wrap Then
                        h = Math.Min(lineH * 3, TextRenderer.MeasureText(g, f.Value, UiTheme.FontBody, New Size(valueW, 0), wrapFlags).Height)
                        h = Math.Max(lineH, h)
                    End If
                    TextRenderer.DrawText(g, f.Label, UiTheme.FontSmall, New Rectangle(x, y + (lineH - UiTheme.FontSmall.Height) \ 2, labelW - UiHelper.Dpi(8), UiTheme.FontSmall.Height),
                                          UiTheme.TextMuted, one)
                    TextRenderer.DrawText(g, f.Value, UiTheme.FontBody, New Rectangle(x + labelW, y, valueW, h), f.Color, If(f.Wrap, wrapFlags, one))
                    y += h + UiHelper.Dpi(7)
                Next
            Next
        End Sub
    End Class

End Class
