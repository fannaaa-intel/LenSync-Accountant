Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Ranked horizontal bars (Top services, Income breakdowns): name and amount on one line, a bar under it
''' scaled to the largest value. One series, so every bar is navy; the track is a faint grey.
''' Shows as many rows as fit: the gaps between rows shrink (down to MinGap) before a row is dropped.
''' ShownCount / TotalCount tell the tile how many made it, so it can say "Top 4 of 5".
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class RankingBars
    Inherits Control

    Private Const MinGap96 As Integer = 3
    Private Const MaxGap96 As Integer = 18

    Private _items As New List(Of ServiceRevenue)
    Private _emptyText As String = "Nothing to show yet."
    Private _shown As Integer

    ''' <summary>Raised when the number of rows that fit changes (resize or new items).</summary>
    Public Event ShownCountChanged As EventHandler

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
        UpdateShownCount()
        Invalidate()
    End Sub

    ''' <summary>Rows given to SetItems.</summary>
    Public ReadOnly Property TotalCount As Integer
        Get
            Return _items.Count
        End Get
    End Property

    ''' <summary>Rows that fit at the current height (≤ TotalCount).</summary>
    Public ReadOnly Property ShownCount As Integer
        Get
            Return _shown
        End Get
    End Property

    Private ReadOnly Property RowHeight As Integer
        Get
            Return UiTheme.FontSmall.Height + UiHelper.Dpi(5) + UiHelper.Dpi(8)
        End Get
    End Property

    ''' <summary>Most rows that fit in the height with at least MinGap between them.</summary>
    Private Function FitCount(height As Integer) As Integer
        Dim minGap As Integer = UiHelper.Dpi(MinGap96)
        For k As Integer = _items.Count To 1 Step -1
            If RowHeight * k + minGap * (k - 1) <= height Then Return k
        Next
        Return 0
    End Function

    Private Sub UpdateShownCount()
        Dim n As Integer = FitCount(Height)
        If n = _shown Then Return
        _shown = n
        RaiseEvent ShownCountChanged(Me, EventArgs.Empty)
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        UpdateShownCount()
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
        Dim rowH As Integer = RowHeight
        Dim n As Integer = FitCount(Height)
        ' Spread the rows over the height: the gap is shared by the n - 1 spaces between rows.
        Dim gap As Integer = If(n > 1, Math.Max(UiHelper.Dpi(MinGap96), Math.Min(UiHelper.Dpi(MaxGap96), (Height - rowH * n) \ (n - 1))), 0)
        Dim max As Decimal = Math.Max(0.01D, _items.Max(Function(i) i.Amount))
        Dim y As Integer = 0
        For Each item In _items.Take(n)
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
