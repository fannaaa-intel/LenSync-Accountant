Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>Color scheme of a RoundedButton.</summary>
Public Enum RoundedButtonStyle
    ''' <summary>Navy fill, white text. Main action on a screen.</summary>
    Primary
    ''' <summary>Gold fill, navy text. Highlighted action.</summary>
    Accent
    ''' <summary>White fill, navy border and text. Cancel / secondary actions.</summary>
    Secondary
    ''' <summary>Red fill, white text. Delete and other destructive actions.</summary>
    Danger
    ''' <summary>No fill or border until hovered; navy text. Low-key links such as "Forgot password?".</summary>
    Ghost
End Enum

''' <summary>
''' Themed button with rounded corners, hover / pressed / disabled states and a keyboard focus ring.
''' Optional icon-font glyph before the text (or alone, centred, when Text is empty) and a chevron after it
''' for buttons that open a menu. Still a real Button: works as AcceptButton / CancelButton, DialogResult, Enter/Space.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class RoundedButton
    Inherits Button

    Private _style As RoundedButtonStyle = RoundedButtonStyle.Primary
    Private _radius As Integer = UiTheme.RadiusInput
    Private _hover As Boolean
    Private _pressed As Boolean
    Private _iconGlyph As String = ""
    Private _showChevron As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or
                 ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or
                 ControlStyles.SupportsTransparentBackColor, True)
        UpdateStyles()
        FlatStyle = FlatStyle.Flat
        FlatAppearance.BorderSize = 0
        Font = UiTheme.FontButton
        Cursor = Cursors.Hand
        UseVisualStyleBackColor = False
    End Sub

    Protected Overrides ReadOnly Property DefaultSize As Size
        Get
            Return New Size(140, 40)
        End Get
    End Property

    <Category("Appearance"), DefaultValue(RoundedButtonStyle.Primary)>
    Public Property ButtonStyle As RoundedButtonStyle
        Get
            Return _style
        End Get
        Set(value As RoundedButtonStyle)
            _style = value
            Invalidate()
        End Set
    End Property

    ''' <summary>Corner radius in logical pixels (scaled for DPI when drawn).</summary>
    <Category("Appearance"), DefaultValue(UiTheme.RadiusInput)>
    Public Property Radius As Integer
        Get
            Return _radius
        End Get
        Set(value As Integer)
            _radius = Math.Max(0, value)
            Invalidate()
        End Set
    End Property

    ''' <summary>Icon-font glyph drawn before the text (see Icons), or empty for none.</summary>
    <Category("Appearance"), DefaultValue("")>
    Public Property IconGlyph As String
        Get
            Return _iconGlyph
        End Get
        Set(value As String)
            _iconGlyph = If(value, "")
            Invalidate()
        End Set
    End Property

    ''' <summary>Small down chevron after the text: the button opens a menu.</summary>
    <Category("Appearance"), DefaultValue(False)>
    Public Property ShowChevron As Boolean
        Get
            Return _showChevron
        End Get
        Set(value As Boolean)
            _showChevron = value
            Invalidate()
        End Set
    End Property

    ''' <summary>Width that fits the icon, the text (or <paramref name="widestText"/>) and the chevron.</summary>
    Public Function PreferredWidth(Optional widestText As String = Nothing) As Integer
        Dim text As String = If(widestText, Me.Text)
        Dim w As Integer = UiHelper.Dpi(32)
        If Not String.IsNullOrEmpty(text) Then w += TextRenderer.MeasureText(text, Font).Width - UiHelper.Dpi(6)
        If _iconGlyph.Length > 0 Then w += IconSize() + If(String.IsNullOrEmpty(text), 0, UiHelper.Dpi(8))
        If _showChevron Then w += UiHelper.Dpi(18)
        If String.IsNullOrEmpty(text) AndAlso Not _showChevron Then w = Math.Max(w, Height)
        Return w
    End Function

    Private Shared Function IconSize() As Integer
        Return UiHelper.Dpi(16)
    End Function

    Private Sub GetColors(ByRef fill As Color, ByRef fore As Color, ByRef border As Color)
        Select Case _style
            Case RoundedButtonStyle.Accent
                fill = UiTheme.Gold : fore = UiTheme.Navy : border = UiTheme.Gold
            Case RoundedButtonStyle.Secondary
                fill = UiTheme.White : fore = UiTheme.Navy : border = UiTheme.CardBorder
            Case RoundedButtonStyle.Danger
                fill = UiTheme.Danger : fore = UiTheme.White : border = UiTheme.Danger
            Case RoundedButtonStyle.Ghost
                Dim behind As Color = UiHelper.EffectiveBackColor(Parent)
                fill = behind : fore = UiTheme.Navy : border = behind
            Case Else
                fill = UiTheme.Navy : fore = UiTheme.TextOnNavy : border = UiTheme.Navy
        End Select

        If Not Enabled Then
            fill = UiHelper.Blend(fill, UiTheme.PageBackground, 0.55F)
            fore = UiHelper.Blend(fore, UiTheme.PageBackground, 0.45F)
            border = UiHelper.Blend(border, UiTheme.PageBackground, 0.55F)
        ElseIf _pressed Then
            If _style = RoundedButtonStyle.Secondary OrElse _style = RoundedButtonStyle.Ghost Then
                fill = UiTheme.CardBorder
            Else
                fill = UiHelper.Blend(fill, Color.Black, 0.18F)
            End If
            border = If(_style = RoundedButtonStyle.Secondary, UiTheme.Navy, fill)
        ElseIf _hover Then
            If _style = RoundedButtonStyle.Ghost Then
                fill = UiTheme.PageBackground
                border = fill
            ElseIf _style = RoundedButtonStyle.Secondary Then
                fill = UiTheme.PageBackground
                border = UiTheme.Navy
            Else
                fill = UiHelper.Blend(fill, UiTheme.White, 0.12F)
                border = fill
            End If
        End If
    End Sub

    Protected Overrides Sub OnPaint(pevent As PaintEventArgs)
        Dim g As Graphics = pevent.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias

        Dim fill, fore, border As Color
        GetColors(fill, fore, border)

        Dim rect As New RectangleF(0.0F, 0.0F, Width - 1.0F, Height - 1.0F)
        Dim r As Single = UiHelper.Dpi(CSng(_radius))
        Using path As GraphicsPath = UiHelper.RoundedRect(rect, r)
            Using b As New SolidBrush(fill)
                g.FillPath(b, path)
            End Using
            Using p As New Pen(border, 1.0F)
                g.DrawPath(p, path)
            End Using
        End Using

        ' Keyboard focus ring (only when the user is tabbing, like standard Windows buttons).
        If Focused AndAlso ShowFocusCues AndAlso Enabled Then
            Dim inset As Single = UiHelper.Dpi(3.0F)
            Dim focusRect As New RectangleF(inset, inset, Width - 1.0F - inset * 2, Height - 1.0F - inset * 2)
            Dim ringColor As Color = If(_style = RoundedButtonStyle.Primary OrElse _style = RoundedButtonStyle.Danger, UiTheme.Gold, UiTheme.Navy)
            Using path As GraphicsPath = UiHelper.RoundedRect(focusRect, Math.Max(1.0F, r - inset))
                Using p As New Pen(ringColor, Math.Max(1.0F, UiHelper.Dpi(1.5F)))
                    g.DrawPath(p, path)
                End Using
            End Using
        End If

        Dim flags As TextFormatFlags = TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or
                                       TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        If Not ShowKeyboardCues Then flags = flags Or TextFormatFlags.HidePrefix
        If _iconGlyph.Length = 0 AndAlso Not _showChevron Then
            Dim textRect As Rectangle = Rectangle.Inflate(ClientRectangle, -UiHelper.Dpi(8), 0)
            TextRenderer.DrawText(g, Text, Font, textRect, fore, flags)
            Return
        End If

        ' Icon, text and chevron centred together as one group.
        Dim hasText As Boolean = Not String.IsNullOrEmpty(Text)
        Dim iconW As Integer = If(_iconGlyph.Length > 0, IconSize(), 0)
        Dim chevW As Integer = If(_showChevron, UiHelper.Dpi(12), 0)
        Dim gap As Integer = UiHelper.Dpi(8)
        Dim maxText As Integer = Math.Max(0, Width - UiHelper.Dpi(16) - iconW - chevW - If(iconW > 0, gap, 0) - If(chevW > 0, UiHelper.Dpi(6), 0))
        Dim textW As Integer = If(hasText, Math.Min(maxText, TextRenderer.MeasureText(g, Text, Font, New Size(Integer.MaxValue, Height),
                                                                                       TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding).Width), 0)
        Dim total As Integer = iconW + textW + If(iconW > 0 AndAlso hasText, gap, 0) + If(chevW > 0, chevW + If(hasText OrElse iconW > 0, UiHelper.Dpi(6), 0), 0)
        Dim x As Integer = (Width - total) \ 2
        If iconW > 0 Then
            Icons.Draw(g, _iconGlyph, UiTheme.FontIcon, fore, New Rectangle(x, 0, iconW, Height))
            x += iconW + If(hasText, gap, 0)
        End If
        If hasText Then
            TextRenderer.DrawText(g, Text, Font, New Rectangle(x, 0, textW, Height), fore,
                                  (flags And Not TextFormatFlags.HorizontalCenter) Or TextFormatFlags.Left Or TextFormatFlags.NoPadding)
            x += textW + UiHelper.Dpi(6)
        End If
        If chevW > 0 Then Icons.Draw(g, Icons.ChevronDown, UiTheme.FontIconSmall, fore, New Rectangle(x, 0, chevW, Height))
    End Sub

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        MyBase.OnMouseEnter(e)
        _hover = True
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = False
        _pressed = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(mevent As MouseEventArgs)
        MyBase.OnMouseDown(mevent)
        If mevent.Button = MouseButtons.Left Then
            _pressed = True
            Invalidate()
        End If
    End Sub

    Protected Overrides Sub OnMouseUp(mevent As MouseEventArgs)
        MyBase.OnMouseUp(mevent)
        _pressed = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        MyBase.OnEnabledChanged(e)
        _hover = False
        _pressed = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnParentBackColorChanged(e As EventArgs)
        MyBase.OnParentBackColorChanged(e)
        Invalidate()
    End Sub

End Class
