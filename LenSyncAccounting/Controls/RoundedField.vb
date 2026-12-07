Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Base of the themed pick-from-a-popup inputs (RoundedDropDown, RoundedDatePicker): a rounded frame the
''' same size and look as RoundedTextBox, its value text, and a glyph on the right. Click, Space, F4 or
''' Alt+Down opens the popup; Up / Down step the value without opening it. Subclasses supply the text and
''' the popup.
''' Borderless = drawn as one segment of a FilterBar (no frame of its own; a soft fill on hover / while open).
''' IconGlyph adds a leading icon; DisplayNote a muted note after the value; IsActive draws the value in
''' semibold navy (a filter that is narrowing the list).
''' </summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public MustInherit Class RoundedField
    Inherits Control

    Private _hover As Boolean
    Private _dropped As Boolean
    Private _borderless As Boolean
    Private _iconGlyph As String = ""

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

    ''' <summary>No frame: one segment of a FilterBar.</summary>
    <Category("Appearance"), DefaultValue(False)>
    Public Property Borderless As Boolean
        Get
            Return _borderless
        End Get
        Set(value As Boolean)
            _borderless = value
            Invalidate()
        End Set
    End Property

    ''' <summary>Icon-font glyph drawn at the left (see Icons), or empty for none.</summary>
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

    ''' <summary>Muted text drawn after the value ("Dec 1 – 4" after "This month"), or "".</summary>
    Protected Overridable Function DisplayNote() As String
        Return ""
    End Function

    ''' <summary>True when the value narrows something (a filter other than "All"): drawn semibold navy.</summary>
    Protected Overridable Function IsActive() As Boolean
        Return False
    End Function

    ''' <summary>Width that fits the icon, <paramref name="text"/> (plus <paramref name="note"/>) and the glyph.</summary>
    Public Function PreferredWidthFor(text As String, Optional note As String = "") As Integer
        Dim w As Integer = UiHelper.Dpi(12) + TextRenderer.MeasureText(If(text, ""), UiTheme.FontLabel).Width + UiHelper.Dpi(4) + UiHelper.Dpi(16) + UiHelper.Dpi(12)
        If _iconGlyph.Length > 0 Then w += UiHelper.Dpi(24)
        If Not String.IsNullOrEmpty(note) Then w += TextRenderer.MeasureText(note, UiTheme.FontSmall).Width + UiHelper.Dpi(4)
        Return w
    End Function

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
        If _borderless Then
            PaintBorderless(g)
            Return
        End If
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

        PaintContent(g)
    End Sub

    Private Sub PaintBorderless(g As Graphics)
        Dim inset As Single = UiHelper.Dpi(4.0F)
        Dim pill As New RectangleF(inset, inset, Width - 1.0F - inset * 2, Height - 1.0F - inset * 2)
        If Enabled AndAlso (_dropped OrElse _hover) AndAlso pill.Width > 0 AndAlso pill.Height > 0 Then
            Using path As GraphicsPath = UiHelper.RoundedRect(pill, UiHelper.Dpi(8.0F))
                Using b As New SolidBrush(If(_dropped, UiTheme.GridSelection, UiTheme.RowHover))
                    g.FillPath(b, path)
                End Using
            End Using
        End If
        If Focused AndAlso ShowFocusCues AndAlso Not _dropped AndAlso pill.Width > 0 Then
            Using path As GraphicsPath = UiHelper.RoundedRect(pill, UiHelper.Dpi(8.0F))
                Using p As New Pen(UiTheme.SecondaryBlue, Math.Max(1.0F, UiHelper.Dpi(1.5F)))
                    g.DrawPath(p, path)
                End Using
            End Using
        End If
        PaintContent(g)
    End Sub

    ''' <summary>Icon, value, note and the glyph on the right.</summary>
    Private Sub PaintContent(g As Graphics)
        Dim pad As Integer = UiHelper.Dpi(12)
        Dim glyphW As Integer = UiHelper.Dpi(16)
        Dim glyphRect As New Rectangle(Width - pad - glyphW, 0, glyphW, Height)
        Icons.Draw(g, Glyph, UiTheme.FontIconSmall, If(Enabled, UiTheme.TextMuted, UiTheme.TextDisabled), glyphRect)
        Dim active As Boolean = Enabled AndAlso IsActive()
        Dim x As Integer = pad
        If _iconGlyph.Length > 0 Then
            Dim iconW As Integer = UiHelper.Dpi(18)
            Icons.Draw(g, _iconGlyph, UiTheme.FontIconSmall,
                       If(Not Enabled, UiTheme.TextDisabled, If(active, UiTheme.Navy, UiTheme.TextMuted)), New Rectangle(x, 0, iconW, Height))
            x += iconW + UiHelper.Dpi(6)
        End If
        Dim room As Integer = Math.Max(0, glyphRect.Left - UiHelper.Dpi(4) - x)
        Dim valueFont As Font = If(active, UiTheme.FontLabel, Me.Font)
        Dim fore As Color = If(Not Enabled, UiTheme.TextDisabled, If(IsPlaceholder(), UiTheme.TextMuted, If(active, UiTheme.Navy, UiTheme.TextPrimary)))
        Const flags As TextFormatFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or
                                         TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding
        Dim text As String = DisplayText()
        Dim textW As Integer = Math.Min(room, UiHelper.TextWidth(g, text, valueFont))
        TextRenderer.DrawText(g, text, valueFont, New Rectangle(x, 0, If(textW < room, textW + UiHelper.Dpi(2), room), Height), fore, flags)
        Dim note As String = DisplayNote()
        Dim noteLeft As Integer = x + textW + UiHelper.Dpi(8)
        If Not String.IsNullOrEmpty(note) AndAlso noteLeft < glyphRect.Left - UiHelper.Dpi(24) Then
            TextRenderer.DrawText(g, note, UiTheme.FontSmall, New Rectangle(noteLeft, 0, glyphRect.Left - UiHelper.Dpi(4) - noteLeft, Height),
                                  If(Enabled, UiTheme.TextMuted, UiTheme.TextDisabled), flags)
        End If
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
