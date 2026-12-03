Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Three-segment bar with a "Weak / Moderate / Strong" label, plus a line with the password rules
''' underneath. Call Evaluate(password) on every change.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class PasswordStrengthMeter
    Inherits Control

    Private _policy As PasswordPolicy = StudioSettings.Defaults().GetPasswordPolicy()
    Private _strength As PasswordStrength = PasswordStrength.None
    Private _problem As String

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
    Public Property Policy As PasswordPolicy
        Get
            Return _policy
        End Get
        Set(value As PasswordPolicy)
            If value IsNot Nothing Then _policy = value
            Invalidate()
        End Set
    End Property

    Public ReadOnly Property Strength As PasswordStrength
        Get
            Return _strength
        End Get
    End Property

    Public Sub Evaluate(password As String, Optional username As String = Nothing)
        _strength = _policy.Strength(password)
        _problem = If(String.IsNullOrEmpty(password), Nothing, _policy.Problem(password, username))
        Invalidate()
    End Sub

    ''' <summary>Height that fits the bar, the label and one or two lines of rules at the given width.</summary>
    Public Function PreferredHeightFor(width As Integer) As Integer
        Dim rules As Size = TextRenderer.MeasureText(_policy.Describe(), Font, New Size(Math.Max(20, width), 0),
                                                     TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
        Return Font.Height + UiHelper.Dpi(10) + Math.Max(rules.Height, Font.Height * 2)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias

        Dim labelText As String
        Dim color As Color
        Dim filled As Integer
        Select Case _strength
            Case PasswordStrength.Weak : labelText = "Weak" : color = UiTheme.Danger : filled = 1
            Case PasswordStrength.Moderate : labelText = "Moderate" : color = UiTheme.DarkGold : filled = 2
            Case PasswordStrength.Strong : labelText = "Strong" : color = UiTheme.Success : filled = 3
            Case Else : labelText = "Password strength" : color = UiTheme.TextMuted : filled = 0
        End Select

        ' Label on the right of the bar row; bar segments share the rest.
        Dim labelWidth As Integer = TextRenderer.MeasureText("Password strength", Font).Width + UiHelper.Dpi(4)
        Dim rowHeight As Integer = Font.Height
        Dim barHeight As Integer = UiHelper.Dpi(6)
        Dim gap As Integer = UiHelper.Dpi(6)
        Dim barTop As Integer = (rowHeight - barHeight) \ 2 + UiHelper.Dpi(2)
        Dim barsWidth As Integer = Math.Max(30, Width - labelWidth - gap)
        Dim segWidth As Single = (barsWidth - gap * 2) / 3.0F

        For i As Integer = 0 To 2
            Dim rect As New RectangleF(i * (segWidth + gap), barTop, segWidth, barHeight)
            Using path As GraphicsPath = UiHelper.RoundedRect(rect, barHeight / 2.0F)
                Using b As New SolidBrush(If(i < filled, color, UiTheme.CardBorder))
                    g.FillPath(b, path)
                End Using
            End Using
        Next
        TextRenderer.DrawText(g, labelText, If(filled > 0, UiTheme.FontLabel, Font),
                              New Rectangle(Width - labelWidth, 0, labelWidth, rowHeight + UiHelper.Dpi(4)), color,
                              TextFormatFlags.Right Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPrefix)

        ' Rules line: what is still missing (red), or the full rule list (muted) when nothing is missing.
        Dim rulesTop As Integer = rowHeight + UiHelper.Dpi(10)
        Dim rulesText As String = If(_problem, _policy.Describe())
        Dim rulesColor As Color = If(_problem Is Nothing, UiTheme.TextMuted, UiTheme.Danger)
        TextRenderer.DrawText(g, rulesText, Font, New Rectangle(0, rulesTop, Width, Height - rulesTop), rulesColor,
                              TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.Left Or TextFormatFlags.Top)
    End Sub

    Protected Overrides Sub OnParentBackColorChanged(e As EventArgs)
        MyBase.OnParentBackColorChanged(e)
        Invalidate()
    End Sub

End Class
