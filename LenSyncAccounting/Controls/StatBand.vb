Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' One white rounded card holding several KPI figures side by side, separated by thin dividers.
''' Each segment has three lines: a muted label with a small status dot, a big value, and one muted
''' caption. A clickable segment raises SegmentClicked (mouse, or Enter / Space while the band has focus).
''' Hovering a segment shows its tooltip with the full value and caption.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class StatBand
    Inherits RoundedPanel

    Private NotInheritable Class Segment
        Public Title As String = ""
        Public Glyph As String = ""
        Public Tip As String = ""
        Public Clickable As Boolean
        Public Highlight As Boolean
        Public Value As String = "—"
        Public Detail As String = ""
        Public DetailColor As Color = UiTheme.TextMuted
        Public Note As String = ""
    End Class

    Private ReadOnly _segments As New List(Of Segment)
    Private ReadOnly _tips As New ToolTip()
    Private _hover As Integer = -1

    ''' <summary>A clickable segment was clicked (or activated from the keyboard).</summary>
    Public Event SegmentClicked(index As Integer)

    Public Sub New()
        SetStyle(ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        BackColor = UiTheme.White
        Radius = UiTheme.RadiusTile
        TabStop = False
        AccessibleRole = AccessibleRole.Grouping
    End Sub

    ''' <summary>Adds a segment; returns its index. The glyph is kept for compatibility but is no longer drawn.</summary>
    Public Function AddSegment(title As String, glyph As String, Optional tip As String = "",
                               Optional clickable As Boolean = False, Optional highlight As Boolean = False) As Integer
        _segments.Add(New Segment With {.Title = title, .Glyph = glyph, .Tip = If(tip, ""), .Clickable = clickable, .Highlight = highlight})
        If clickable Then TabStop = True
        Invalidate()
        Return _segments.Count - 1
    End Function

    ''' <summary>Value text, detail (its color drives the status dot) and a muted note after it.</summary>
    Public Sub SetValues(index As Integer, value As String, detail As String, detailColor As Color, Optional note As String = "")
        If index < 0 OrElse index >= _segments.Count Then Return
        Dim s As Segment = _segments(index)
        s.Value = If(value, "")
        s.Detail = If(detail, "")
        s.DetailColor = detailColor
        s.Note = If(note, "")
        AccessibleDescription = String.Join("; ", _segments.Select(Function(x) $"{x.Title} {x.Value} {x.Detail} {x.Note}".Trim()))
        Invalidate()
    End Sub

    ''' <summary>Every segment shows <paramref name="value"/> (e.g. "—" while loading).</summary>
    Public Sub SetAll(value As String, detail As String)
        For i As Integer = 0 To _segments.Count - 1
            SetValues(i, value, detail, UiTheme.TextMuted)
        Next
    End Sub

    Private Function SegmentRect(i As Integer) As Rectangle
        Dim n As Integer = Math.Max(1, _segments.Count)
        Dim w As Integer = Width \ n
        Return New Rectangle(i * w, 0, If(i = n - 1, Width - i * w, w), Height)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim inset As Integer = UiHelper.Dpi(6)
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or
                                       TextFormatFlags.EndEllipsis

        For i As Integer = 0 To _segments.Count - 1
            Dim s As Segment = _segments(i)
            Dim r As Rectangle = SegmentRect(i)
            Dim tile As New RectangleF(r.X + inset, inset, r.Width - inset * 2 - 1, Height - inset * 2 - 1)

            ' Divider on the left, except next to a tinted segment or at the very left.
            If i > 0 AndAlso Not s.Highlight AndAlso Not _segments(i - 1).Highlight Then
                Using p As New Pen(UiTheme.CardBorder, 1.0F)
                    g.DrawLine(p, r.X, UiHelper.Dpi(16), r.X, Height - UiHelper.Dpi(16))
                End Using
            End If

            If s.Highlight Then
                Using path As GraphicsPath = UiHelper.RoundedRect(tile, UiHelper.Dpi(12.0F))
                    Using b As New SolidBrush(UiTheme.LightGold)
                        g.FillPath(b, path)
                    End Using
                End Using
            ElseIf s.Clickable AndAlso i = _hover Then
                Using path As GraphicsPath = UiHelper.RoundedRect(tile, UiHelper.Dpi(12.0F))
                    Using b As New SolidBrush(UiTheme.RowHover)
                        g.FillPath(b, path)
                    End Using
                End Using
            End If
            If s.Clickable AndAlso (i = _hover OrElse (Focused AndAlso ShowFocusCues)) Then
                Using path As GraphicsPath = UiHelper.RoundedRect(tile, UiHelper.Dpi(12.0F))
                    Using p As New Pen(If(s.Highlight, UiTheme.Gold, UiTheme.SecondaryBlue), Math.Max(1.0F, UiHelper.Dpi(1.5F)))
                        g.DrawPath(p, path)
                    End Using
                End Using
            End If

            Dim pad As Integer = UiHelper.Dpi(18)
            Dim x As Integer = r.X + inset + UiHelper.Dpi(14)
            Dim w As Integer = Math.Max(0, r.Right - inset - UiHelper.Dpi(12) - x)

            ' Line 1: status dot + label.
            Dim labelH As Integer = UiTheme.FontLabel.Height
            Dim dot As Integer = UiHelper.Dpi(8)
            Using b As New SolidBrush(s.DetailColor)
                g.FillEllipse(b, x, pad + (labelH - dot) \ 2, dot, dot)
            End Using
            Dim labelLeft As Integer = x + dot + UiHelper.Dpi(8)
            TextRenderer.DrawText(g, s.Title, UiTheme.FontLabel,
                                  New Rectangle(labelLeft, pad, Math.Max(0, x + w - labelLeft), labelH),
                                  UiTheme.TextMuted, one)

            ' Line 3: caption (detail and note joined, one muted line) at the bottom.
            Dim captionH As Integer = UiTheme.FontSmall.Height
            Dim captionTop As Integer = Height - pad - captionH
            Dim caption As String = If(s.Detail.Length > 0 AndAlso s.Note.Length > 0, s.Detail & "  ·  " & s.Note, s.Detail & s.Note)
            ' Narrow segments (1366 px): when detail + note don't fit, show the detail alone rather than cutting
            ' an amount in half. The tooltip still has both.
            If s.Detail.Length > 0 AndAlso s.Note.Length > 0 AndAlso UiHelper.TextWidth(g, caption, UiTheme.FontSmall) > w Then caption = s.Detail
            If caption.Length > 0 Then
                TextRenderer.DrawText(g, caption, UiTheme.FontSmall, New Rectangle(x, captionTop, w, captionH), UiTheme.TextMuted, one)
            End If

            ' Line 2: the big value, centered in the space between label and caption.
            Dim valueFont As Font = UiTheme.FontAmountTile
            If UiHelper.TextWidth(g, s.Value, valueFont) > w Then valueFont = UiTheme.FontAmountTileSmall
            Dim space As Integer = captionTop - (pad + labelH)
            Dim valueTop As Integer = pad + labelH + Math.Max(0, (space - valueFont.Height) \ 2)
            TextRenderer.DrawText(g, s.Value, valueFont, New Rectangle(x - UiHelper.Dpi(1), valueTop, w, valueFont.Height),
                                  UiTheme.TextPrimary, one)
        Next
    End Sub

    Private Shared Function TipFor(s As Segment) As String
        Dim line As String = $"{s.Title}: {s.Value}  ·  {s.Detail}{If(s.Note.Length > 0, "  ·  " & s.Note, "")}"
        Return If(s.Tip.Length > 0, line & Environment.NewLine & s.Tip, line)
    End Function

    Private Function HitTest(p As Point) As Integer
        For i As Integer = 0 To _segments.Count - 1
            If SegmentRect(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim i As Integer = HitTest(e.Location)
        If i = _hover Then Return
        _hover = i
        Cursor = If(i >= 0 AndAlso _segments(i).Clickable, Cursors.Hand, Cursors.Default)
        _tips.SetToolTip(Me, If(i >= 0, TipFor(_segments(i)), ""))
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = -1
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        Dim i As Integer = HitTest(e.Location)
        If i >= 0 AndAlso _segments(i).Clickable Then RaiseEvent SegmentClicked(i)
    End Sub

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode <> Keys.Enter AndAlso e.KeyCode <> Keys.Space Then Return
        Dim i As Integer = _segments.FindIndex(Function(s) s.Clickable)
        If i >= 0 Then
            e.Handled = True
            RaiseEvent SegmentClicked(i)
        End If
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then _tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class