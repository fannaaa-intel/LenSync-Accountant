Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Item of the slim navy icon sidebar: gold icon with a small label under it. The active item has a
''' gold rounded background with navy icon and text. A real Button, so Tab / Enter / Space work.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class SidebarButton
    Inherits Button

    Private _glyph As String = ""
    Private _active As Boolean
    Private _hover As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        UpdateStyles()
        FlatStyle = FlatStyle.Flat
        FlatAppearance.BorderSize = 0
        BackColor = UiTheme.Navy
        Font = UiTheme.FontSidebar
        Cursor = Cursors.Hand
        UseVisualStyleBackColor = False
    End Sub

    ''' <summary>Icon from Icons (icon font code point).</summary>
    <Category("Appearance"), DefaultValue("")>
    Public Property Glyph As String
        Get
            Return _glyph
        End Get
        Set(value As String)
            _glyph = If(value, "")
            Invalidate()
        End Set
    End Property

    <Category("Appearance"), DefaultValue(False)>
    Public Property IsActive As Boolean
        Get
            Return _active
        End Get
        Set(value As Boolean)
            _active = value
            AccessibleDescription = If(value, "Current screen", Nothing)
            Invalidate()
        End Set
    End Property

    Protected Overrides Sub OnPaint(pevent As PaintEventArgs)
        Dim g As Graphics = pevent.Graphics
        g.Clear(UiTheme.Navy)
        g.SmoothingMode = SmoothingMode.AntiAlias

        Dim fill As Color = UiTheme.Navy
        Dim iconColor As Color = UiTheme.Gold
        Dim textColor As Color = UiTheme.TextOnNavyMuted
        If _active Then
            fill = UiTheme.Gold : iconColor = UiTheme.Navy : textColor = UiTheme.Navy
        ElseIf _hover OrElse (Focused AndAlso ShowFocusCues) Then
            fill = UiTheme.NavyHover : textColor = UiTheme.TextOnNavy
        End If

        If fill <> UiTheme.Navy Then
            Using path = UiHelper.RoundedRect(New RectangleF(0, 0, Width - 1.0F, Height - 1.0F), UiHelper.Dpi(12.0F))
                Using b As New SolidBrush(fill)
                    g.FillPath(b, path)
                End Using
            End Using
        End If

        Dim labelH As Integer = Font.Height
        Dim iconH As Integer = UiTheme.FontIconLarge.Height
        Dim gap As Integer = UiHelper.Dpi(4)
        Dim top As Integer = (Height - iconH - gap - labelH) \ 2
        Icons.Draw(g, _glyph, UiTheme.FontIconLarge, iconColor, New Rectangle(0, top, Width, iconH))
        TextRenderer.DrawText(g, Text, Font, New Rectangle(0, top + iconH + gap, Width, labelH), textColor,
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine Or
                              TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding)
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

End Class
