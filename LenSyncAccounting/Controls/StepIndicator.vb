Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' "1 Account — 2 Verify — 3 Reset" progress row. Done steps are navy with a check, the current step
''' is gold, later steps are grey.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class StepIndicator
    Inherits Control

    Private _steps As String() = {"Step 1", "Step 2", "Step 3"}
    Private _current As Integer

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or
                 ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or
                 ControlStyles.SupportsTransparentBackColor, True)
        SetStyle(ControlStyles.Selectable, False)
        UpdateStyles()
        Font = UiTheme.FontSmall
    End Sub

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Steps As String()
        Get
            Return _steps
        End Get
        Set(value As String())
            If value IsNot Nothing AndAlso value.Length > 0 Then _steps = value
            Invalidate()
        End Set
    End Property

    ''' <summary>Zero-based index of the current step.</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property CurrentStep As Integer
        Get
            Return _current
        End Get
        Set(value As Integer)
            _current = Math.Max(0, Math.Min(_steps.Length - 1, value))
            Invalidate()
        End Set
    End Property

    Public ReadOnly Property PreferredRowHeight As Integer
        Get
            Return UiHelper.Dpi(26) + UiHelper.Dpi(6) + Font.Height
        End Get
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias

        Dim n As Integer = _steps.Length
        Dim d As Integer = UiHelper.Dpi(26)
        Dim slot As Single = Width / CSng(n)
        Dim cy As Single = d / 2.0F

        ' Connector lines first, so the circles sit on top of them.
        For i As Integer = 0 To n - 2
            Dim x1 As Single = slot * i + slot / 2 + d / 2.0F + UiHelper.Dpi(4)
            Dim x2 As Single = slot * (i + 1) + slot / 2 - d / 2.0F - UiHelper.Dpi(4)
            Using p As New Pen(If(i < _current, UiTheme.Navy, UiTheme.CardBorder), Math.Max(1.0F, UiHelper.Dpi(2.0F)))
                g.DrawLine(p, x1, cy, x2, cy)
            End Using
        Next

        For i As Integer = 0 To n - 1
            Dim cx As Single = slot * i + slot / 2
            Dim circle As New RectangleF(cx - d / 2.0F, 0, d, d)
            Dim fill, fore, labelColor As Color
            If i < _current Then
                fill = UiTheme.Navy : fore = UiTheme.Gold : labelColor = UiTheme.TextPrimary
            ElseIf i = _current Then
                fill = UiTheme.Gold : fore = UiTheme.Navy : labelColor = UiTheme.DarkGold
            Else
                fill = UiTheme.CardBorder : fore = UiTheme.TextMuted : labelColor = UiTheme.TextMuted
            End If
            Using b As New SolidBrush(fill)
                g.FillEllipse(b, circle)
            End Using
            Dim mark As String = If(i < _current, "✓", (i + 1).ToString())
            TextRenderer.DrawText(g, mark, UiTheme.FontLabel, Rectangle.Round(circle), fore,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
            Dim labelRect As New Rectangle(CInt(slot * i), d + UiHelper.Dpi(6), CInt(slot), Font.Height + UiHelper.Dpi(2))
            TextRenderer.DrawText(g, _steps(i), If(i = _current, UiTheme.FontLabel, Font), labelRect, labelColor,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.Top Or TextFormatFlags.NoPrefix)
        Next
    End Sub

    Protected Overrides Sub OnParentBackColorChanged(e As EventArgs)
        MyBase.OnParentBackColorChanged(e)
        Invalidate()
    End Sub

End Class
