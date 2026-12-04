Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Base of the themed pick-from-a-popup inputs (RoundedDropDown, RoundedDatePicker): a rounded frame the
''' same size and look as RoundedTextBox, its value text, and a glyph on the right. Click, Space, F4 or
''' Alt+Down opens the popup; Up / Down step the value without opening it. Subclasses supply the text and
''' the popup.
''' </summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public MustInherit Class RoundedField
    Inherits Control

    Private _hover As Boolean
    Private _dropped As Boolean

    Protected Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable Or ControlStyles.SupportsTransparentBackColor, True)
        UpdateStyles()
        Font = UiTheme.FontBody
        TabStop = True
        Cursor = Cursors.Hand
        AccessibleRole = AccessibleRole.ComboBox
    End Sub

    Protected Overrides ReadOnly Property DefaultSize As Size
        Get
            Return New Size(160, 40)
        End Get
    End Property

    ''' <summary>Text shown in the box.</summary>
    Protected MustOverride Function DisplayText() As String

    ''' <summary>True when the text is a placeholder ("Any date"): drawn muted.</summary>
    Protected Overridable Function IsPlaceholder() As Boolean
        Return False
    End Function

    Protected MustOverride ReadOnly Property Glyph As String

    ''' <summary>Shows the popup under the box.</summary>
    Protected MustOverride Sub OpenPopup()

    ''' <summary>Up (-1) / Down (+1) without opening the popup.</summary>
    Protected MustOverride Sub StepValue(delta As Integer)

    ''' <summary>Subclasses call this when their popup opens and closes (keeps the frame navy meanwhile).</summary>
    Protected Sub SetDropped(value As Boolean)
        _dropped = value
        Invalidate()
    End Sub

    Protected Sub RefreshText()
        AccessibleDescription = DisplayText()
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim active As Boolean = _dropped OrElse (Focused AndAlso ShowFocusCues)
        Dim bw As Single = If(active, Math.Max(1.0F, CSng(Math.Round(UiHelper.Dpi(1.5F)))), 1.0F)
        Dim inset As Single = Math.Max(0.0F, (bw - 1.0F) / 2.0F)
        Dim rect As New RectangleF(inset, inset, Width - 1.0F - inset * 2, Height - 1.0F - inset * 2)
        If rect.Width <= 0 OrElse rect.Height <= 0 Then Return
        Using path As GraphicsPath = UiHelper.RoundedRect(rect, UiHelper.Dpi(CSng(UiTheme.RadiusInput)))
            Using b As New SolidBrush(If(Enabled, If(_hover AndAlso Not active, UiTheme.RowHover, UiTheme.White), UiTheme.PageBackground))
                g.FillPath(b, path)
            End Using
            Using p As New Pen(If(active, UiTheme.Navy, UiTheme.CardBorder), bw)
                g.DrawPath(p, path)
            End Using
        End Using

        Dim pad As Integer = UiHelper.Dpi(12)
        Dim glyphW As Integer = UiHelper.Dpi(16)
        Dim glyphRect As New Rectangle(Width - pad - glyphW, 0, glyphW, Height)
        Icons.Draw(g, Glyph, UiTheme.FontIconSmall, If(Enabled, UiTheme.TextMuted, UiTheme.TextDisabled), glyphRect)
        Dim fore As Color = If(Not Enabled, UiTheme.TextDisabled, If(IsPlaceholder(), UiTheme.TextMuted, UiTheme.TextPrimary))
        TextRenderer.DrawText(g, DisplayText(), Font, New Rectangle(pad, 0, Math.Max(0, glyphRect.Left - pad - UiHelper.Dpi(4)), Height), fore,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or
                              TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
    End Sub

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        MyBase.OnMouseEnter(e)
        _hover = True
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button <> MouseButtons.Left OrElse Not Enabled Then Return
        Focus()
        If Not _dropped Then OpenPopup()
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.Up, Keys.Down, Keys.Alt Or Keys.Down : Return True
        End Select
        Return MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.Handled Then Return
        If e.KeyCode = Keys.F4 OrElse e.KeyCode = Keys.Space OrElse (e.Alt AndAlso e.KeyCode = Keys.Down) Then
            e.Handled = True
            OpenPopup()
        ElseIf e.KeyCode = Keys.Up Then
            e.Handled = True
            StepValue(-1)
        ElseIf e.KeyCode = Keys.Down Then
            e.Handled = True
            StepValue(1)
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

    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        MyBase.OnEnabledChanged(e)
        Cursor = If(Enabled, Cursors.Hand, Cursors.Default)
        Invalidate()
    End Sub

End Class
