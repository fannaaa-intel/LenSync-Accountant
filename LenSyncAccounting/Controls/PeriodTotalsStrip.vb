Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' White rounded card listing the Daily / Weekly / Monthly / Annual totals one under another (label,
''' date range, amount on the right), under a title and a muted caption ("Verified only · cash basis").
''' The row matching the screen's date filter is tinted with a gold marker. Clicking a row raises
''' SegmentClicked with its index.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class PeriodTotalsStrip
    Inherits RoundedPanel

    Private _items As New List(Of RevenuePeriodTotal)
    Private _selected As Integer = -1
    Private _hover As Integer = -1
    Private _caption As String = ""
    Private _title As String = "Totals"

    Public Event SegmentClicked(index As Integer)

    Public Sub New()
        SetStyle(ControlStyles.ResizeRedraw, True)
        Padding = Padding.Empty
        BackColor = UiTheme.White
        Radius = UiTheme.RadiusTile
    End Sub

    ''' <summary>Heading at the top ("Revenue totals", "Expense totals").</summary>
    <Category("Appearance"), DefaultValue("Totals")>
    Public Property Title As String
        Get
            Return _title
        End Get
        Set(value As String)
            _title = If(value, "")
            Invalidate()
        End Set
    End Property

    ''' <summary>The four totals, and a muted caption shown next to the title ("Verified only").</summary>
    Public Sub SetItems(items As IEnumerable(Of RevenuePeriodTotal), caption As String)
        _items = If(items, Enumerable.Empty(Of RevenuePeriodTotal)).ToList()
        _caption = If(caption, "")
        AccessibleDescription = String.Join("; ", _items.Select(Function(i) $"{i.Label} {Formatters.Peso(i.Amount)}"))
        Invalidate()
    End Sub

    ''' <summary>Row drawn as selected (-1 = none).</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property SelectedIndex As Integer
        Get
            Return _selected
        End Get
        Set(value As Integer)
            If _selected = value Then Return
            _selected = value
            Invalidate()
        End Set
    End Property

    Private ReadOnly Property ListTop As Integer
        Get
            Return UiHelper.Dpi(14) + UiTheme.FontTileTitle.Height + UiHelper.Dpi(10)
        End Get
    End Property

    Private Function RowRect(i As Integer) As Rectangle
        Dim n As Integer = Math.Max(1, _items.Count)
        Dim top As Integer = ListTop
        Dim h As Integer = Math.Max(1, (Height - top - UiHelper.Dpi(8)) \ n)
        Return New Rectangle(UiHelper.Dpi(8), top + i * h, Math.Max(0, Width - UiHelper.Dpi(16)), h)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or
                                       TextFormatFlags.EndEllipsis Or TextFormatFlags.VerticalCenter
        Dim pad As Integer = UiHelper.Dpi(18)

        ' Title, caption on the right.
        Dim titleTop As Integer = UiHelper.Dpi(14)
        Dim titleH As Integer = UiTheme.FontTileTitle.Height
        Dim titleW As Integer = UiHelper.TextWidth(g, _title, UiTheme.FontTileTitle)
        TextRenderer.DrawText(g, _title, UiTheme.FontTileTitle, New Rectangle(pad, titleTop, titleW + UiHelper.Dpi(2), titleH), UiTheme.TextPrimary, one)
        Dim capLeft As Integer = pad + titleW + UiHelper.Dpi(12)
        TextRenderer.DrawText(g, _caption, UiTheme.FontSmall, New Rectangle(capLeft, titleTop, Math.Max(0, Width - pad - capLeft), titleH),
                              UiTheme.TextMuted, one Or TextFormatFlags.Right)

        ' Hairline under the title, and the width of the label column so the date ranges line up.
        Dim divY As Integer = ListTop - UiHelper.Dpi(5)
        Using divPen As New Pen(Color.FromArgb(40, UiTheme.TextMuted), 1.0F)
            g.DrawLine(divPen, pad, divY, Width - pad, divY)
        End Using
        Dim labelCol As Integer = 0
        For Each it As RevenuePeriodTotal In _items
            labelCol = Math.Max(labelCol, UiHelper.TextWidth(g, it.Label, UiTheme.FontLabel))
        Next

        For i As Integer = 0 To _items.Count - 1
            Dim item As RevenuePeriodTotal = _items(i)
            Dim r As Rectangle = RowRect(i)
            Dim pill As New RectangleF(r.X, r.Y + 1, r.Width - 1, r.Height - 2)
            If i = _selected OrElse i = _hover Then
                Using path As GraphicsPath = UiHelper.RoundedRect(pill, UiHelper.Dpi(8.0F))
                    Using b As New SolidBrush(If(i = _selected, UiTheme.LightGold, UiTheme.RowHover))
                        g.FillPath(b, path)
                    End Using
                End Using
            End If
            If i = _selected Then
                Dim barH As Single = Math.Max(UiHelper.Dpi(10.0F), pill.Height - UiHelper.Dpi(12.0F))
                Using path As GraphicsPath = UiHelper.RoundedRect(New RectangleF(r.X + UiHelper.Dpi(7), r.Y + (r.Height - barH) / 2, UiHelper.Dpi(3.0F), barH),
                                                                  UiHelper.Dpi(1.5F))
                    Using b As New SolidBrush(UiTheme.Gold)
                        g.FillPath(b, path)
                    End Using
                End Using
            End If

            ' Faint separator between rows (not next to the selected or hovered row).
            If i < _items.Count - 1 AndAlso i <> _selected AndAlso i + 1 <> _selected AndAlso i <> _hover AndAlso i + 1 <> _hover Then
                Using sepPen As New Pen(Color.FromArgb(28, UiTheme.TextMuted), 1.0F)
                    g.DrawLine(sepPen, r.X + UiHelper.Dpi(14), r.Bottom, r.Right - UiHelper.Dpi(14), r.Bottom)
                End Using
            End If

            Dim x As Integer = r.X + UiHelper.Dpi(20)
            Dim amount As String = Formatters.Peso(item.Amount)
            Dim amountW As Integer = UiHelper.TextWidth(g, amount, UiTheme.FontBodyBold)
            Dim amountLeft As Integer = r.Right - UiHelper.Dpi(14) - amountW
            Dim amountColor As Color = If(i = _selected, UiTheme.DarkGold, If(item.Amount = 0, UiTheme.TextMuted, UiTheme.TextPrimary))
            TextRenderer.DrawText(g, amount, UiTheme.FontBodyBold, New Rectangle(amountLeft, r.Y, amountW + UiHelper.Dpi(2), r.Height),
                                  amountColor, one)
            Dim labelW As Integer = UiHelper.TextWidth(g, item.Label, UiTheme.FontLabel)
            TextRenderer.DrawText(g, item.Label, UiTheme.FontLabel, New Rectangle(x, r.Y, labelW + UiHelper.Dpi(2), r.Height),
                                  If(i = _selected, UiTheme.DarkGold, UiTheme.TextPrimary), one)
            Dim range As String = If(item.Range Is Nothing, "", Formatters.DateRange(item.Range.Start, item.Range.EndExclusive.AddDays(-1)))
            Dim rangeLeft As Integer = x + labelCol + UiHelper.Dpi(14)
            TextRenderer.DrawText(g, range, UiTheme.FontSmall, New Rectangle(rangeLeft, r.Y, Math.Max(0, amountLeft - UiHelper.Dpi(8) - rangeLeft), r.Height),
                                  UiTheme.TextMuted, one)
        Next
    End Sub

    Private Function HitTest(p As Point) As Integer
        For i As Integer = 0 To _items.Count - 1
            If RowRect(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim i As Integer = HitTest(e.Location)
        If i <> _hover Then
            _hover = i
            Cursor = If(i >= 0, Cursors.Hand, Cursors.Default)
            Invalidate()
        End If
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = -1
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        Dim i As Integer = HitTest(e.Location)
        If i >= 0 Then RaiseEvent SegmentClicked(i)
    End Sub

End Class