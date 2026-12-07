Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' One rounded bar that holds several filter inputs side by side (search, dates, drop-downs), separated by
''' thin dividers, so they read as one control instead of a row of separate boxes. Put Borderless inputs in
''' it with AddSegment; a width of 0 makes that segment take the spare width. SetSegmentVisible hides one
''' (it takes no room).
''' The frame turns blue while any segment has focus.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class FilterBar
    Inherits Control

    Private ReadOnly _segments As New List(Of Control)
    Private ReadOnly _widths As New Dictionary(Of Control, Integer)
    Private ReadOnly _hidden As New HashSet(Of Control)

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
        SetStyle(ControlStyles.Selectable, False)
        UpdateStyles()
        BackColor = UiTheme.White
        TabStop = False
    End Sub

    ''' <summary>Adds an input at the end. width96 = its width in logical pixels, or 0 to take the spare width.</summary>
    Public Sub AddSegment(c As Control, width96 As Integer)
        _segments.Add(c)
        _widths(c) = width96
        Controls.Add(c)
        AddHandler c.Enter, Sub(s, e) Invalidate()
        AddHandler c.Leave, Sub(s, e) Invalidate()
        PerformLayout()
    End Sub

    ''' <summary>Changes a segment's width (logical pixels; 0 = spare width).</summary>
    Public Sub SetSegmentWidth(c As Control, width96 As Integer)
        If Not _widths.ContainsKey(c) OrElse _widths(c) = width96 Then Return
        _widths(c) = width96
        PerformLayout()
    End Sub

    ''' <summary>Shows or hides a segment; a hidden one takes no room.</summary>
    Public Sub SetSegmentVisible(c As Control, visible As Boolean)
        If visible Then _hidden.Remove(c) Else _hidden.Add(c)
        c.Visible = visible
        PerformLayout()
    End Sub

    ''' <summary>Segments currently shown, in order (tracked here: Control.Visible reads False off screen).</summary>
    Private Function Shown() As List(Of Control)
        Return _segments.Where(Function(c) Not _hidden.Contains(c)).ToList()
    End Function

    ''' <summary>Width that fits the shown segments exactly (a spare-width segment counts as 240 logical px).</summary>
    Public Function NaturalWidth() As Integer
        Dim list As List(Of Control) = Shown()
        Dim w As Integer = UiHelper.Dpi(6) * 2 + DividerGap() * Math.Max(0, list.Count - 1)
        For Each c In list
            w += UiHelper.Dpi(If(_widths(c) > 0, _widths(c), 240))
        Next
        Return w
    End Function

    Private Function DividerGap() As Integer
        Return UiHelper.Dpi(1)
    End Function

    Protected Overrides Sub OnLayout(levent As LayoutEventArgs)
        MyBase.OnLayout(levent)
        Dim list As List(Of Control) = Shown()
        If list.Count = 0 Then Return
        Dim edge As Integer = UiHelper.Dpi(6)     ' clear of the rounded corners
        Dim top As Integer = UiHelper.Dpi(2)
        Dim h As Integer = Math.Max(0, Height - top * 2)
        Dim avail As Integer = Width - edge * 2 - DividerGap() * (list.Count - 1)
        Dim fixedSum As Integer = list.Where(Function(c) _widths(c) > 0).Sum(Function(c) UiHelper.Dpi(_widths(c)))
        Dim flexCount As Integer = list.Where(Function(c) _widths(c) <= 0).Count()
        Dim flexW As Integer = If(flexCount > 0, Math.Max(UiHelper.Dpi(120), (avail - fixedSum) \ flexCount), 0)
        Dim x As Integer = edge
        For i As Integer = 0 To list.Count - 1
            Dim c As Control = list(i)
            Dim w As Integer = If(_widths(c) > 0, UiHelper.Dpi(_widths(c)), flexW)
            If i = list.Count - 1 Then w = Math.Max(UiHelper.Dpi(40), Width - edge - x)
            c.SetBounds(x, top, w, h)
            x += w + DividerGap()
        Next
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim focused As Boolean = ContainsFocus
        Dim bw As Single = If(focused, Math.Max(1.0F, CSng(Math.Round(UiHelper.Dpi(1.5F)))), 1.0F)
        Dim inset As Single = Math.Max(0.0F, (bw - 1.0F) / 2.0F)
        Using path As GraphicsPath = UiHelper.RoundedRect(New RectangleF(inset, inset, Width - 1.0F - inset * 2, Height - 1.0F - inset * 2),
                                                          UiHelper.Dpi(CSng(UiTheme.RadiusInput) + 2))
            Using b As New SolidBrush(BackColor)
                g.FillPath(b, path)
            End Using
            Using p As New Pen(If(focused, UiTheme.SecondaryBlue, UiTheme.CardBorder), bw)
                g.DrawPath(p, path)
            End Using
        End Using
        g.SmoothingMode = SmoothingMode.None
        Dim list As List(Of Control) = Shown()
        Using p As New Pen(UiTheme.CardBorder, 1.0F)
            For i As Integer = 1 To list.Count - 1
                Dim x As Integer = list(i).Left - DividerGap()
                g.DrawLine(p, x, UiHelper.Dpi(10), x, Height - UiHelper.Dpi(11))
            Next
        End Using
    End Sub

End Class
