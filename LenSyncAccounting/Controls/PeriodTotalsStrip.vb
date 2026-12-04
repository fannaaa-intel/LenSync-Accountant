Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' White rounded strip with the Daily / Weekly / Monthly / Annual revenue totals side by side (label,
''' date range, amount). The segment matching the screen's date filter is underlined in gold.
''' Clicking a segment raises SegmentClicked with its index.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class PeriodTotalsStrip
    Inherits RoundedPanel

    Private _items As New List(Of RevenuePeriodTotal)
    Private _selected As Integer = -1
    Private _hover As Integer = -1
    Private _caption As String = ""

    Public Event SegmentClicked(index As Integer)

    Public Sub New()
        SetStyle(ControlStyles.ResizeRedraw, True)
        Padding = Padding.Empty
        Cursor = Cursors.Hand
    End Sub

    ''' <summary>The four totals, and a muted caption drawn on the left ("Verified only").</summary>
    Public Sub SetItems(items As IEnumerable(Of RevenuePeriodTotal), caption As String)
        _items = If(items, Enumerable.Empty(Of RevenuePeriodTotal)).ToList()
        _caption = If(caption, "")
        AccessibleDescription = String.Join("; ", _items.Select(Function(i) $"{i.Label} {Formatters.Peso(i.Amount)}"))
        Invalidate()
    End Sub

    ''' <summary>Segment drawn as selected (-1 = none).</summary>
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

    Private ReadOnly Property CaptionWidth As Integer
        Get
            Return UiHelper.Dpi(170)
        End Get
    End Property

    Private Function SegmentRect(i As Integer) As Rectangle
        Dim left As Integer = CaptionWidth
        Dim n As Integer = Math.Max(1, _items.Count)
        Dim w As Integer = (Width - left) \ n
        Return New Rectangle(left + i * w, 0, If(i = n - 1, Width - left - i * w, w), Height)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis
        Dim pad As Integer = UiHelper.Dpi(18)

        ' Left caption: title + note.
        Dim titleH As Integer = UiTheme.FontTileTitle.Height
        Dim noteH As Integer = UiTheme.FontSmall.Height
        Dim top As Integer = (Height - titleH - UiHelper.Dpi(2) - noteH) \ 2
        TextRenderer.DrawText(g, "Revenue totals", UiTheme.FontTileTitle, New Rectangle(pad, top, CaptionWidth - pad, titleH), UiTheme.TextPrimary, one)
        TextRenderer.DrawText(g, _caption, UiTheme.FontSmall, New Rectangle(pad, top + titleH + UiHelper.Dpi(2), CaptionWidth - pad, noteH),
                              UiTheme.TextMuted, one)

        Dim labelH As Integer = UiTheme.FontLabel.Height
        Dim amountH As Integer = UiTheme.FontHeading.Height
        Dim blockTop As Integer = (Height - labelH - UiHelper.Dpi(2) - amountH) \ 2
        For i As Integer = 0 To _items.Count - 1
            Dim item As RevenuePeriodTotal = _items(i)
            Dim r As Rectangle = SegmentRect(i)
            If i = _hover Then
                Using b As New SolidBrush(UiTheme.RowHover)
                    g.FillRectangle(b, New Rectangle(r.X + 1, UiHelper.Dpi(6), r.Width - 2, Height - UiHelper.Dpi(12)))
                End Using
            End If
            Using p As New Pen(UiTheme.CardBorder, 1.0F)
                g.DrawLine(p, r.X, UiHelper.Dpi(12), r.X, Height - UiHelper.Dpi(12))
            End Using
            Dim x As Integer = r.X + pad
            Dim w As Integer = Math.Max(0, r.Width - pad * 2)
            Dim labelW As Integer = UiHelper.TextWidth(g, item.Label, UiTheme.FontLabel)
            TextRenderer.DrawText(g, item.Label, UiTheme.FontLabel, New Rectangle(x, blockTop, w, labelH),
                                  If(i = _selected, UiTheme.DarkGold, UiTheme.TextMuted), one)
            Dim range As String = If(item.Range Is Nothing, "",
                                     Formatters.DateRange(item.Range.Start, item.Range.EndExclusive.AddDays(-1)))
            TextRenderer.DrawText(g, "  ·  " & range, UiTheme.FontSmall,
                                  New Rectangle(x + labelW, blockTop + (labelH - noteH) \ 2, Math.Max(0, w - labelW), noteH), UiTheme.TextMuted, one)
            TextRenderer.DrawText(g, Formatters.Peso(item.Amount), UiTheme.FontHeading,
                                  New Rectangle(x - UiHelper.Dpi(1), blockTop + labelH + UiHelper.Dpi(2), w, amountH), UiTheme.TextPrimary, one)
            If i = _selected Then
                g.SmoothingMode = SmoothingMode.AntiAlias
                Dim barH As Integer = UiHelper.Dpi(3)
                Using path = UiHelper.RoundedRect(New RectangleF(x, Height - UiHelper.Dpi(8) - barH, Math.Min(w, UiHelper.Dpi(56)), barH), barH / 2.0F)
                    Using b As New SolidBrush(UiTheme.Gold)
                        g.FillPath(b, path)
                    End Using
                End Using
                g.SmoothingMode = SmoothingMode.None
            End If
        Next
    End Sub

    Private Function HitTest(p As Point) As Integer
        For i As Integer = 0 To _items.Count - 1
            If SegmentRect(i).Contains(p) Then Return i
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
