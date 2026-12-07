Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' A rounded pill: a choice inside the Filters panel (Selected = navy fill), or an active filter under the
''' filter bar (Removable shows an ✕). Clicks with the mouse, Enter or Space raise Click; it takes focus with Tab.
''' </summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public Class FilterChip
    Inherits Control

    Private _selected As Boolean
    Private _removable As Boolean
    Private _hover As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable Or ControlStyles.SupportsTransparentBackColor, True)
        UpdateStyles()
        Font = UiTheme.FontSmall
        Cursor = Cursors.Hand
        TabStop = True
        BackColor = UiTheme.White
    End Sub

    Public Property Selected As Boolean
        Get
            Return _selected
        End Get
        Set(value As Boolean)
            _selected = value
            AccessibleRole = If(_removable, AccessibleRole.PushButton, AccessibleRole.RadioButton)
            Invalidate()
        End Set
    End Property

    Public Property Removable As Boolean
        Get
            Return _removable
        End Get
        Set(value As Boolean)
            _removable = value
            Invalidate()
        End Set
    End Property

    Private Function TextFont() As Font
        Return If(_selected OrElse _removable, UiTheme.FontLabel, UiTheme.FontSmall)
    End Function

    Public Function PreferredWidth() As Integer
        Using g As Graphics = CreateGraphics()
            Dim w As Integer = UiHelper.TextWidth(g, Text, TextFont()) + UiHelper.Dpi(26)
            If _removable Then w += UiHelper.Dpi(18)
            Return w
        End Using
    End Function

    Public Shared Function PreferredHeight() As Integer
        Return UiHelper.Dpi(30)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim r As New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F)
        Dim fill As Color, border As Color, fore As Color
        If _removable Then
            fill = If(_hover, UiHelper.Blend(UiTheme.SecondaryBlue, UiTheme.White, 0.84F), UiTheme.InfoSoft)
            border = UiHelper.Blend(UiTheme.SecondaryBlue, UiTheme.White, 0.65F)
            fore = UiTheme.Navy
        ElseIf _selected Then
            fill = UiTheme.Navy : border = UiTheme.Navy : fore = UiTheme.White
        Else
            fill = If(_hover, UiTheme.RowHover, UiTheme.White)
            border = If(_hover, UiTheme.SecondaryBlue, UiTheme.CardBorder)
            fore = UiTheme.TextPrimary
        End If
        Using path As GraphicsPath = UiHelper.RoundedRect(r, r.Height / 2.0F)
            Using b As New SolidBrush(fill)
                g.FillPath(b, path)
            End Using
            Using p As New Pen(border, 1.0F)
                g.DrawPath(p, path)
            End Using
        End Using
        If Focused AndAlso ShowFocusCues Then
            Using path As GraphicsPath = UiHelper.RoundedRect(New RectangleF(1.5F, 1.5F, Width - 3.5F, Height - 3.5F), (Height - 3.5F) / 2.0F)
                Using p As New Pen(If(_selected AndAlso Not _removable, UiTheme.Gold, UiTheme.SecondaryBlue), Math.Max(1.0F, UiHelper.Dpi(1.5F)))
                    g.DrawPath(p, path)
                End Using
            End Using
        End If
        Dim pad As Integer = UiHelper.Dpi(13)
        Dim textRight As Integer = Width - pad - If(_removable, UiHelper.Dpi(18), 0)
        TextRenderer.DrawText(g, Text, TextFont(), New Rectangle(pad, 0, Math.Max(0, textRight - pad), Height), fore,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or
                              TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis)
        If _removable Then
            Dim x As New Rectangle(Width - pad - UiHelper.Dpi(14), 0, UiHelper.Dpi(14), Height)
            Icons.Draw(g, Icons.Clear, UiTheme.FontIconSmall, UiTheme.SecondaryBlue, x)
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

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space OrElse (_removable AndAlso (e.KeyCode = Keys.Delete OrElse e.KeyCode = Keys.Back)) Then
            e.Handled = True
            OnClick(EventArgs.Empty)
        End If
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        If keyData = Keys.Enter Then Return True
        Return MyBase.IsInputKey(keyData)
    End Function

End Class

''' <summary>
''' The "Filters" segment of a FilterBar. Instead of one drop-down per filter in the bar, the less used
''' filters (category / service, method, status, review) live in one panel that opens under this button,
''' each as a row of chips. The button shows how many are in use (gold badge); ActiveFilterChips lists them
''' under the bar so they can be removed one by one.
''' Each facet is backed by an existing RoundedDropDown (not shown) whose item 0 means "All": the panel only
''' sets its SelectedIndex, so the screen's own SelectedIndexChanged handlers keep doing the reloading.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class FilterFacetsButton
    Inherits Control

    Public NotInheritable Class Facet
        Public Property Title As String = ""
        Public Property Hint As String = ""
        Public Property Source As RoundedDropDown
        ''' <summary>False hides the facet (panel, badge and chips), e.g. in a view the filter doesn't apply to.</summary>
        Public Property Available As Boolean = True

        Public ReadOnly Property IsActive As Boolean
            Get
                Return Available AndAlso Source.SelectedIndex > 0
            End Get
        End Property
    End Class

    Private ReadOnly _facets As New List(Of Facet)
    Private ReadOnly _drop As New ToolStripDropDown()
    Private ReadOnly _panel As New Panel()
    Private _hover As Boolean
    Private _dropped As Boolean
    Private _rebuildPending As Boolean

    ''' <summary>A facet changed (from the panel, a chip, or code). ActiveFilterChips and the screen's layout listen.</summary>
    Public Event ActiveChanged As EventHandler

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable Or ControlStyles.SupportsTransparentBackColor, True)
        UpdateStyles()
        BackColor = UiTheme.White
        Cursor = Cursors.Hand
        TabStop = True
        AccessibleRole = AccessibleRole.ButtonDropDown
        AccessibleName = "Filters"
        UiHelper.SetDoubleBuffered(_panel)
        _panel.BackColor = UiTheme.White
        Dim host As New ToolStripControlHost(_panel) With {.Margin = Padding.Empty, .Padding = Padding.Empty, .AutoSize = False}
        _drop.Items.Add(host)
        _drop.Padding = New Padding(UiHelper.Dpi(2))
        _drop.BackColor = UiTheme.White
        _drop.Renderer = New ToolStripProfessionalRenderer(New RoundedDropDown.MenuColors()) With {.RoundedEdges = False}
        AddHandler _drop.Closed,
            Sub(s, e)
                _dropped = False
                Invalidate()
            End Sub
    End Sub

    ''' <summary>Adds a filter. Item 0 of the source must be the "All ..." choice.</summary>
    Public Function AddFacet(title As String, source As RoundedDropDown, Optional hint As String = "") As Facet
        Dim f As New Facet With {.Title = title, .Source = source, .Hint = If(hint, "")}
        _facets.Add(f)
        AddHandler source.SelectedIndexChanged, Sub(s, e) OnFacetChanged()
        Invalidate()
        Return f
    End Function

    Public ReadOnly Property Facets As IReadOnlyList(Of Facet)
        Get
            Return _facets
        End Get
    End Property

    ''' <summary>Shows or hides a facet (e.g. Breakdowns view).</summary>
    Public Sub SetAvailable(source As RoundedDropDown, available As Boolean)
        Dim f As Facet = _facets.FirstOrDefault(Function(x) x.Source Is source)
        If f Is Nothing OrElse f.Available = available Then Return
        f.Available = available
        OnFacetChanged()
    End Sub

    Public ReadOnly Property ActiveCount As Integer
        Get
            Return _facets.Where(Function(f) f.IsActive).Count()
        End Get
    End Property

    ''' <summary>
    ''' What "Reset all" / "Clear filters" run. A screen sets it to reset every facet with one reload; without
    ''' it each facet is set back to "All" one by one.
    ''' </summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property ResetAction As Action

    ''' <summary>Sets every available facet back to "All".</summary>
    Public Sub ResetAll()
        If ResetAction IsNot Nothing Then
            ResetAction.Invoke()
            Return
        End If
        For Each f In _facets
            If f.Available Then f.Source.SelectedIndex = 0
        Next
    End Sub

    Private Sub OnFacetChanged()
        AccessibleDescription = If(ActiveCount = 0, "No filters in use", $"{ActiveCount} in use")
        Invalidate()
        If _dropped AndAlso Not _rebuildPending Then
            ' Rebuild after the chip's Click has finished (it is one of the controls being replaced).
            _rebuildPending = True
            BeginInvoke(New Action(Sub()
                                       _rebuildPending = False
                                       If _dropped Then BuildPanel(keepFocusOn:=TryCast(_panel.ContainsFocusedChipTag(), String))
                                   End Sub))
        End If
        RaiseEvent ActiveChanged(Me, EventArgs.Empty)
    End Sub

    ''' <summary>Width the segment needs ("Filters" + badge + chevron), in logical pixels.</summary>
    Public Function PreferredWidth96() As Integer
        Using g As Graphics = CreateGraphics()
            Dim w As Integer = UiHelper.TextWidth(g, "Filters", UiTheme.FontLabel)
            Return CInt(Math.Ceiling(w / UiHelper.DpiScale)) + 14 + 16 + 8 + 22 + 8 + 16 + 14
        End Using
    End Function

#Region "Button"

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias
        If _hover OrElse _dropped OrElse (Focused AndAlso ShowFocusCues) Then
            Using path As GraphicsPath = UiHelper.RoundedRect(New RectangleF(UiHelper.Dpi(3), UiHelper.Dpi(5), Width - UiHelper.Dpi(6), Height - UiHelper.Dpi(10)),
                                                              UiHelper.Dpi(8.0F))
                Using b As New SolidBrush(UiTheme.RowHover)
                    g.FillPath(b, path)
                End Using
                If Focused AndAlso ShowFocusCues Then
                    Using p As New Pen(UiTheme.SecondaryBlue, Math.Max(1.0F, UiHelper.Dpi(1.5F)))
                        g.DrawPath(p, path)
                    End Using
                End If
            End Using
        End If
        Dim n As Integer = ActiveCount
        Dim x As Integer = UiHelper.Dpi(14)
        Dim color As Color = If(Enabled, If(n > 0, UiTheme.Navy, UiTheme.TextPrimary), UiTheme.TextDisabled)
        Icons.Draw(g, Icons.Filter, UiTheme.FontIconSmall, If(n > 0, UiTheme.Navy, UiTheme.TextMuted), New Rectangle(x, 0, UiHelper.Dpi(16), Height))
        x += UiHelper.Dpi(16) + UiHelper.Dpi(8)
        Dim font As Font = If(n > 0, UiTheme.FontLabel, UiTheme.FontBody)
        Dim tw As Integer = UiHelper.TextWidth(g, "Filters", font)
        TextRenderer.DrawText(g, "Filters", font, New Rectangle(x, 0, tw + UiHelper.Dpi(2), Height), color,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        x += tw + UiHelper.Dpi(8)
        If n > 0 Then
            Dim d As Integer = UiHelper.Dpi(20)
            Dim badge As New Rectangle(x, (Height - d) \ 2, d, d)
            Using b As New SolidBrush(UiTheme.Gold)
                g.FillEllipse(b, badge)
            End Using
            TextRenderer.DrawText(g, n.ToString(Formatters.Culture), UiTheme.FontCaption, badge, UiTheme.Navy,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix)
        End If
        Icons.Draw(g, Icons.ChevronDown, UiTheme.FontIconSmall, UiTheme.TextMuted,
                   New Rectangle(Width - UiHelper.Dpi(30), 0, UiHelper.Dpi(16), Height))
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

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
        Parent?.Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
        Parent?.Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button <> MouseButtons.Left Then Return
        Focus()
        ' A click while open: the drop-down has just closed itself on this mouse-down; don't reopen it.
        If _dropped OrElse (DateTime.Now - _closedAt).TotalMilliseconds < 200 Then Return
        OpenPanel()
    End Sub

    Private _closedAt As DateTime = DateTime.MinValue

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space OrElse e.KeyCode = Keys.F4 OrElse (e.Alt AndAlso e.KeyCode = Keys.Down) Then
            e.Handled = True
            OpenPanel()
        End If
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        If keyData = Keys.Enter Then Return True
        Return MyBase.IsInputKey(keyData)
    End Function

#End Region

#Region "Panel"

    Public Sub OpenPanel()
        If Not Enabled OrElse _facets.All(Function(f) Not f.Available) Then Return
        ' As tall as fits on this screen, below or above the button (the drop-down flips up when there is more room there).
        Dim area As Rectangle = Screen.FromControl(Me).WorkingArea
        Dim top As Integer = PointToScreen(Point.Empty).Y
        Dim below As Integer = area.Bottom - (top + Height + UiHelper.Dpi(4)) - UiHelper.Dpi(8)
        Dim above As Integer = top - area.Top - UiHelper.Dpi(12)
        _maxHeight = Math.Max(UiHelper.Dpi(260), Math.Max(below, above))
        BuildPanel(Nothing)
        _dropped = True
        Invalidate()
        ' Right-aligned under the button, so it never runs off the card's right edge.
        _drop.Show(Me, New Point(Width - _drop.Width, Height + UiHelper.Dpi(4)))
        Dim first As Control = _panel.Controls.OfType(Of FilterChip)().FirstOrDefault(Function(c) c.Selected)
        first?.Focus()
        RemoveHandler _drop.Closed, AddressOf RememberClose
        AddHandler _drop.Closed, AddressOf RememberClose
    End Sub

    Private Sub RememberClose(sender As Object, e As ToolStripDropDownClosedEventArgs)
        _closedAt = DateTime.Now
    End Sub

    Private _maxHeight As Integer = Integer.MaxValue

    ''' <summary>
    ''' Lays out: header (Filters · Reset), then per facet a caption, optional hint and a wrap of chips, then Done.
    ''' Taller than _maxHeight: the panel scrolls (built again with room for the scroll bar), keeping its scroll position.
    ''' </summary>
    Private Sub BuildPanel(keepFocusOn As String, Optional scrollReserve As Integer = 0)
        Dim scrollY As Integer = -_panel.AutoScrollPosition.Y
        _panel.SuspendLayout()
        _panel.AutoScrollPosition = Point.Empty
        For Each c As Control In _panel.Controls.Cast(Of Control)().ToList()
            c.Dispose()
        Next
        _panel.Controls.Clear()

        Dim pad As Integer = UiHelper.Dpi(18)
        Dim width As Integer = UiHelper.Dpi(440)
        Dim inner As Integer = width - pad * 2 - scrollReserve
        Dim gap As Integer = UiHelper.Dpi(8)
        Dim chipH As Integer = FilterChip.PreferredHeight()
        Dim y As Integer = pad

        Dim title As New Label With {.Text = "Filters", .Font = UiTheme.FontTileTitle, .ForeColor = UiTheme.TextPrimary,
                                     .AutoSize = False, .Bounds = New Rectangle(pad, y, inner \ 2, UiHelper.Dpi(24)),
                                     .TextAlign = ContentAlignment.MiddleLeft, .BackColor = UiTheme.White}
        _panel.Controls.Add(title)
        Dim reset As New LinkLabel With {.Text = "Reset all", .Font = UiTheme.FontLabel, .AutoSize = False,
                                         .LinkColor = UiTheme.SecondaryBlue, .ActiveLinkColor = UiTheme.Navy,
                                         .DisabledLinkColor = UiTheme.TextDisabled, .LinkBehavior = LinkBehavior.HoverUnderline,
                                         .TextAlign = ContentAlignment.MiddleRight, .BackColor = UiTheme.White,
                                         .Bounds = New Rectangle(pad + inner \ 2, y, inner - inner \ 2, UiHelper.Dpi(24)),
                                         .Enabled = ActiveCount > 0, .TabStop = True}
        AddHandler reset.LinkClicked, Sub(s, e) ResetAll()
        _panel.Controls.Add(reset)
        y += UiHelper.Dpi(24) + UiHelper.Dpi(10)

        Dim tab As Integer = 0
        Dim focusTarget As Control = Nothing
        For Each f In _facets.Where(Function(x) x.Available)
            ' Divider + caption
            Dim cap As New Label With {.Text = f.Title.ToUpperInvariant(), .Font = UiTheme.FontCaption,
                                       .ForeColor = If(f.IsActive, UiTheme.DarkGold, UiTheme.TextMuted),
                                       .AutoSize = False, .Bounds = New Rectangle(pad, y, inner, UiHelper.Dpi(18)), .BackColor = UiTheme.White}
            _panel.Controls.Add(cap)
            y += UiHelper.Dpi(18)
            If f.Hint.Length > 0 Then
                Dim hint As New Label With {.Text = f.Hint, .Font = UiTheme.FontSmall, .ForeColor = UiTheme.TextMuted,
                                            .AutoSize = False, .BackColor = UiTheme.White}
                Dim hs As Size = TextRenderer.MeasureText(f.Hint, UiTheme.FontSmall, New Size(inner, Integer.MaxValue), TextFormatFlags.WordBreak)
                hint.Bounds = New Rectangle(pad, y, inner, hs.Height + UiHelper.Dpi(2))
                _panel.Controls.Add(hint)
                y += hint.Height
            End If
            y += UiHelper.Dpi(6)

            Dim x As Integer = pad
            Dim items As String() = f.Source.Items
            For i As Integer = 0 To items.Length - 1
                Dim index As Integer = i
                Dim facet As Facet = f
                Dim chip As New FilterChip With {.Text = If(i = 0, "All", items(i)), .Selected = f.Source.SelectedIndex = i,
                                                 .TabIndex = tab, .AccessibleName = $"{f.Title}: {items(i)}",
                                                 .Tag = f.Title & ChrW(0) & i.ToString(Globalization.CultureInfo.InvariantCulture)}
                tab += 1
                Dim cw As Integer = Math.Min(inner, chip.PreferredWidth())
                If x > pad AndAlso x + cw > pad + inner Then
                    x = pad
                    y += chipH + gap
                End If
                chip.Bounds = New Rectangle(x, y, cw, chipH)
                AddHandler chip.Click, Sub(s, e) facet.Source.SelectedIndex = index
                _panel.Controls.Add(chip)
                If keepFocusOn IsNot Nothing AndAlso CStr(chip.Tag) = keepFocusOn Then focusTarget = chip
                x += cw + gap
            Next
            y += chipH + UiHelper.Dpi(18)
        Next

        Dim done As New RoundedButton With {.Text = "Done", .ButtonStyle = RoundedButtonStyle.Primary, .TabIndex = tab + 1}
        Dim dw As Integer = Math.Max(UiHelper.Dpi(96), done.PreferredWidth())
        done.Bounds = New Rectangle(pad + inner - dw, y, dw, UiHelper.Dpi(36))
        AddHandler done.Click, Sub(s, e) _drop.Close(ToolStripDropDownCloseReason.ItemClicked)
        _panel.Controls.Add(done)
        Dim count As New Label With {.Text = If(ActiveCount = 0, "No filters in use", Formatters.Count(ActiveCount, "filter in use", "filters in use")),
                                     .Font = UiTheme.FontSmall, .ForeColor = UiTheme.TextMuted, .AutoSize = False, .BackColor = UiTheme.White,
                                     .TextAlign = ContentAlignment.MiddleLeft, .Bounds = New Rectangle(pad, y, inner - dw - gap, UiHelper.Dpi(36))}
        _panel.Controls.Add(count)
        y += UiHelper.Dpi(36) + pad

        If y > _maxHeight AndAlso scrollReserve = 0 Then
            _panel.ResumeLayout(False)
            BuildPanel(keepFocusOn, SystemInformation.VerticalScrollBarWidth)
            Return
        End If
        _panel.AutoScroll = y > _maxHeight
        _panel.Size = New Size(width, Math.Min(y, _maxHeight))
        Dim host As ToolStripControlHost = DirectCast(_drop.Items(0), ToolStripControlHost)
        host.Size = _panel.Size
        _panel.ResumeLayout(True)
        If _panel.AutoScroll AndAlso scrollY > 0 Then _panel.AutoScrollPosition = New Point(0, scrollY)
        If focusTarget IsNot Nothing Then focusTarget.Focus()
    End Sub

#End Region

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            _drop.Dispose()
            _panel.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

End Class

Friend Module FilterPanelExtensions
    ''' <summary>Tag of the chip that has focus inside the panel (to keep focus there after a rebuild), or Nothing.</summary>
    <Runtime.CompilerServices.Extension>
    Friend Function ContainsFocusedChipTag(panel As Panel) As Object
        Return panel.Controls.OfType(Of FilterChip)().FirstOrDefault(Function(c) c.Focused)?.Tag
    End Function
End Module

''' <summary>
''' The filters in use, as removable chips under the filter bar ("Category: Rent ✕"), followed by
''' "Clear filters". Hidden (zero height in the screen's layout) when nothing is in use.
''' </summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public Class ActiveFilterChips
    Inherits Control

    Private _button As FilterFacetsButton
    Private ReadOnly _clear As New LinkLabel()

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.SupportsTransparentBackColor, True)
        SetStyle(ControlStyles.Selectable, False)
        UpdateStyles()
        BackColor = UiTheme.White
        TabStop = False
        _clear.Text = "Clear filters"
        _clear.Font = UiTheme.FontLabel
        _clear.AutoSize = True
        _clear.LinkColor = UiTheme.SecondaryBlue
        _clear.ActiveLinkColor = UiTheme.Navy
        _clear.LinkBehavior = LinkBehavior.HoverUnderline
        _clear.BackColor = UiTheme.White
        AddHandler _clear.LinkClicked, Sub(s, e) _button?.ResetAll()
    End Sub

    Public Sub Bind(button As FilterFacetsButton)
        _button = button
        AddHandler button.ActiveChanged, Sub(s, e) Rebuild()
        Rebuild()
    End Sub

    Public ReadOnly Property HasChips As Boolean
        Get
            Return _button IsNot Nothing AndAlso _button.ActiveCount > 0
        End Get
    End Property

    Private Sub Rebuild()
        SuspendLayout()
        For Each c As Control In Controls.Cast(Of Control)().ToList()
            If c IsNot _clear Then c.Dispose()
        Next
        Controls.Clear()
        If HasChips Then
            For Each f In _button.Facets.Where(Function(x) x.IsActive)
                Dim facet As FilterFacetsButton.Facet = f
                Dim chip As New FilterChip With {.Removable = True, .Text = $"{f.Title}: {f.Source.SelectedItem}",
                                                 .AccessibleName = $"Remove filter {f.Title}: {f.Source.SelectedItem}"}
                AddHandler chip.Click, Sub(s, e) facet.Source.SelectedIndex = 0
                Controls.Add(chip)
            Next
            Controls.Add(_clear)
        End If
        ResumeLayout(False)
        PerformLayout()
        Invalidate()
    End Sub

    Protected Overrides Sub OnLayout(levent As LayoutEventArgs)
        MyBase.OnLayout(levent)
        Dim x As Integer = 0
        Dim h As Integer = FilterChip.PreferredHeight()
        Dim gap As Integer = UiHelper.Dpi(8)
        For Each chip In Controls.OfType(Of FilterChip)()
            Dim w As Integer = Math.Min(chip.PreferredWidth(), Math.Max(UiHelper.Dpi(80), Width - x))
            chip.SetBounds(x, (Height - h) \ 2, w, h)
            x += w + gap
        Next
        If Controls.Contains(_clear) Then
            _clear.Location = New Point(x + UiHelper.Dpi(4), (Height - _clear.PreferredHeight) \ 2)
        End If
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(UiHelper.EffectiveBackColor(Parent))
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then _clear.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
