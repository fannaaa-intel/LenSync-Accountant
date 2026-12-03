Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Ranked horizontal bars (Top services): name and amount on one line, a bar under it scaled to the
''' largest value. One series, so every bar is navy; the track is a faint grey.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class RankingBars
    Inherits Control

    Private _items As New List(Of ServiceRevenue)
    Private _emptyText As String = "Nothing to show yet."

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw, True)
        UpdateStyles()
        BackColor = UiTheme.White
    End Sub

    Public Sub SetItems(items As IEnumerable(Of ServiceRevenue), emptyText As String)
        _items = If(items, Enumerable.Empty(Of ServiceRevenue)).ToList()
        _emptyText = emptyText
        AccessibleDescription = String.Join("; ", _items.Select(Function(i) $"{i.Name} {Formatters.Peso(i.Amount)}"))
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis

        If _items.Count = 0 Then
            TextRenderer.DrawText(g, _emptyText, UiTheme.FontSmall, ClientRectangle, UiTheme.TextMuted,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
            Return
        End If

        Dim textH As Integer = UiTheme.FontSmall.Height
        Dim barH As Integer = UiHelper.Dpi(8)
        Dim rowH As Integer = textH + UiHelper.Dpi(5) + barH
        Dim gap As Integer = Math.Max(UiHelper.Dpi(8), Math.Min(UiHelper.Dpi(18), (Height - rowH * _items.Count) \ Math.Max(1, _items.Count)))
        Dim max As Decimal = Math.Max(0.01D, _items.Max(Function(i) i.Amount))
        Dim y As Integer = 0
        For Each item In _items
            If y + rowH > Height Then Exit For
            Dim amountText As String = Formatters.Peso(item.Amount)
            Dim amountW As Integer = UiHelper.TextWidth(g, amountText, UiTheme.FontLabel)
            TextRenderer.DrawText(g, item.Name, UiTheme.FontSmall, New Rectangle(0, y, Math.Max(0, Width - amountW - UiHelper.Dpi(8)), textH),
                                  UiTheme.TextPrimary, one)
            TextRenderer.DrawText(g, amountText, UiTheme.FontLabel, New Rectangle(Width - amountW, y, amountW, textH), UiTheme.TextPrimary, one)

            Dim barTop As Integer = y + textH + UiHelper.Dpi(5)
            Using path = UiHelper.RoundedRect(New RectangleF(0, barTop, Width - 1, barH), barH / 2.0F)
                Using b As New SolidBrush(UiTheme.TrackOnWhite)
                    g.FillPath(b, path)
                End Using
            End Using
            Dim fillW As Single = CSng((Width - 1) * (item.Amount / max))
            Using path = UiHelper.RoundedRect(New RectangleF(0, barTop, Math.Max(barH, fillW), barH), barH / 2.0F)
                Using b As New SolidBrush(UiTheme.Navy)
                    g.FillPath(b, path)
                End Using
            End Using
            y += rowH + gap
        Next
    End Sub

End Class
