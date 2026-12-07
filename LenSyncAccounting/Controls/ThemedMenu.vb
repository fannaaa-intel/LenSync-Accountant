''' <summary>
''' Pop-up menus in the app theme (white, light-blue highlight, icon-font glyphs as item images): the
''' "More" and "Export" buttons and the grids' right-click menus.
''' </summary>
Public NotInheritable Class ThemedMenu

    Private Sub New()
    End Sub

    Private Shared ReadOnly _glyphCache As New Dictionary(Of String, Bitmap)

    Public Shared Function Create() As ContextMenuStrip
        Dim m As New ContextMenuStrip() With {
            .ShowImageMargin = True,
            .ShowCheckMargin = False,
            .Font = UiTheme.FontBody,
            .Padding = New Padding(0, UiHelper.Dpi(4), 0, UiHelper.Dpi(4)),
            .ImageScalingSize = New Size(UiHelper.Dpi(16), UiHelper.Dpi(16))}
        m.Renderer = New ToolStripProfessionalRenderer(New RoundedDropDown.MenuColors()) With {.RoundedEdges = False}
        Return m
    End Function

    ''' <summary>Adds an item with an optional icon glyph; danger = red text (destructive actions).</summary>
    Public Shared Function AddItem(menu As ContextMenuStrip, text As String, glyph As String, onClick As Action,
                                   Optional danger As Boolean = False) As ToolStripMenuItem
        Dim item As New ToolStripMenuItem(text) With {
            .Padding = New Padding(UiHelper.Dpi(4), UiHelper.Dpi(4), UiHelper.Dpi(12), UiHelper.Dpi(4))}
        If Not String.IsNullOrEmpty(glyph) Then item.Image = GlyphImage(glyph, If(danger, UiTheme.Danger, UiTheme.Navy))
        If danger Then item.ForeColor = UiTheme.Danger
        If onClick IsNot Nothing Then AddHandler item.Click, Sub(s, e) onClick()
        menu.Items.Add(item)
        Return item
    End Function

    Public Shared Function AddSeparator(menu As ContextMenuStrip) As ToolStripSeparator
        Dim sep As New ToolStripSeparator()
        menu.Items.Add(sep)
        Return sep
    End Function

    ''' <summary>Opens the menu under a button, right edges aligned.</summary>
    Public Shared Sub ShowBelow(menu As ContextMenuStrip, anchor As Control)
        menu.Show(anchor, New Point(anchor.Width, anchor.Height + UiHelper.Dpi(4)), ToolStripDropDownDirection.BelowLeft)
    End Sub

    ''' <summary>
    ''' Hides separators that would sit at the top, the bottom or next to another one once some items
    ''' are hidden (call it from the menu's Opening handler after setting Available).
    ''' </summary>
    Public Shared Sub TidySeparators(menu As ContextMenuStrip)
        Dim lastWasSeparator As Boolean = True    ' nothing shown yet: a separator here would lead
        Dim lastSeparator As ToolStripSeparator = Nothing
        For Each item As ToolStripItem In menu.Items
            Dim sep As ToolStripSeparator = TryCast(item, ToolStripSeparator)
            If sep IsNot Nothing Then
                sep.Available = Not lastWasSeparator
                If sep.Available Then lastSeparator = sep
                lastWasSeparator = lastWasSeparator OrElse sep.Available
            ElseIf item.Available Then
                lastWasSeparator = False
                lastSeparator = Nothing
            End If
        Next
        If lastSeparator IsNot Nothing Then lastSeparator.Available = False   ' trailing
    End Sub

    ''' <summary>A small bitmap of an icon-font glyph (cached; shared for the life of the app).</summary>
    Public Shared Function GlyphImage(glyph As String, color As Color) As Bitmap
        Dim key As String = glyph & "|" & color.ToArgb().ToString()
        Dim bmp As Bitmap = Nothing
        If _glyphCache.TryGetValue(key, bmp) Then Return bmp
        Dim size As Integer = UiHelper.Dpi(16)
        bmp = New Bitmap(size, size)
        ' Transparent, grayscale anti-aliasing: the item may be drawn on the white menu or the blue highlight.
        Using g As Graphics = Graphics.FromImage(bmp)
            g.Clear(Color.Transparent)
            g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit
            Using b As New SolidBrush(color), sf As New StringFormat() With {
                    .Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
                g.DrawString(glyph, UiTheme.FontIconSmall, b, New RectangleF(0, 0, size, size), sf)
            End Using
        End Using
        _glyphCache(key) = bmp
        Return bmp
    End Function

End Class
