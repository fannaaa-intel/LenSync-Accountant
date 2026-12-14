Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>A friendly "nothing here yet": an icon, a short headline and one or two lines that say what to expect.</summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public Class EmptyState
    Inherits Control

    Private _glyph As String = ""
    Private _message As String = ""

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw, True)
        UpdateStyles()
        BackColor = UiTheme.White
        TabStop = False
    End Sub

    Public Sub SetContent(glyph As String, headline As String, message As String)
        _glyph = glyph
        Text = headline
        _message = message
        AccessibleName = headline
        AccessibleDescription = message
        Invalidate()
    End Sub

    Public ReadOnly Property Message As String
        Get
            Return _message
        End Get
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Const centered As TextFormatFlags = TextFormatFlags.HorizontalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix
        Dim titleH As Integer = UiTheme.FontLabel.Height
        Dim messageH As Integer = TextRenderer.MeasureText(g, _message, UiTheme.FontSmall, New Size(Width, 0), centered).Height
        Dim chip As Integer = UiHelper.Dpi(36)
        Dim gap As Integer = UiHelper.Dpi(6)
        ' A short tile drops the icon before it cuts the text.
        Dim showChip As Boolean = chip + gap + titleH + UiHelper.Dpi(2) + messageH <= Height
        Dim y As Integer = Math.Max(0, (Height - If(showChip, chip + gap, 0) - titleH - UiHelper.Dpi(2) - messageH) \ 2)
        If showChip Then
            Dim chipRect As New Rectangle((Width - chip) \ 2, y, chip, chip)
            Using b As New SolidBrush(UiTheme.LightGold)
                g.FillEllipse(b, chipRect)
            End Using
            Icons.Draw(g, _glyph, UiTheme.FontIcon, UiTheme.DarkGold, chipRect)
            y += chip + gap
        End If
        TextRenderer.DrawText(g, Text, UiTheme.FontLabel, New Rectangle(0, y, Width, titleH), UiTheme.TextPrimary,
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        y += titleH + UiHelper.Dpi(2)
        TextRenderer.DrawText(g, _message, UiTheme.FontSmall, New Rectangle(0, y, Width, Math.Max(0, Height - y)), UiTheme.TextMuted, centered)
    End Sub

End Class
