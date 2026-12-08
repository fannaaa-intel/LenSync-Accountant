Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' The app's slim scroll bar, apart from the control that owns the pixels: a rounded thumb with no arrow
''' buttons that widens under the mouse and turns navy while dragged, over a faint track that shows only on
''' hover. Used by ThemedScrollBar (pages, text boxes) and painted straight onto ThemedGrid.
''' Units are whatever the owner scrolls by: pixels for pages, rows or lines for grids and text boxes.
''' </summary>
Public NotInheritable Class ScrollBarModel

    ''' <summary>Width of the bar's hit area (the thumb itself is thinner).</summary>
    Public Shared ReadOnly Thickness As Integer = UiHelper.Dpi(12)

    Private ReadOnly _owner As Control
    Private ReadOnly _vertical As Boolean
    Private ReadOnly _repeat As New Timer()
    Private _bounds As Rectangle
    Private _maximum As Integer
    Private _viewport As Integer
    Private _value As Integer
    Private _hover As Boolean
    Private _hoverThumb As Boolean
    Private _dragging As Boolean
    Private _dragStartPos As Integer
    Private _dragStartValue As Integer
    Private _repeatPoint As Point

    ''' <summary>The user moved the thumb (drag or click on the track). Read Value and scroll the content.</summary>
    Public Event Scrolled As EventHandler

    Public Sub New(owner As Control, vertical As Boolean)
        _owner = owner
        _vertical = vertical
        AddHandler _repeat.Tick,
            Sub(s, e)
                _repeat.Interval = 50
                PageStep()
            End Sub
    End Sub

    Public ReadOnly Property Vertical As Boolean
        Get
            Return _vertical
        End Get
    End Property

    ''' <summary>The bar's area in the owner's client coordinates.</summary>
    Public Property Bounds As Rectangle
        Get
            Return _bounds
        End Get
        Set(value As Rectangle)
            If value = _bounds Then Return
            Invalidate()
            _bounds = value
            Invalidate()
        End Set
    End Property

    Public ReadOnly Property Value As Integer
        Get
            Return _value
        End Get
    End Property

    Public ReadOnly Property Viewport As Integer
        Get
            Return _viewport
        End Get
    End Property

    ''' <summary>The content is longer than the view, so the bar is shown.</summary>
    Public ReadOnly Property IsNeeded As Boolean
        Get
            Return _viewport > 0 AndAlso _maximum > _viewport
        End Get
    End Property

    Public ReadOnly Property MaxValue As Integer
        Get
            Return Math.Max(0, _maximum - _viewport)
        End Get
    End Property

    ''' <summary>Content length, visible length and current position (clamped).</summary>
    Public Sub SetRange(maximum As Integer, viewport As Integer, value As Integer)
        maximum = Math.Max(0, maximum)
        viewport = Math.Max(0, viewport)
        value = Math.Max(0, Math.Min(value, Math.Max(0, maximum - viewport)))
        If maximum = _maximum AndAlso viewport = _viewport AndAlso value = _value Then Return
        _maximum = maximum
        _viewport = viewport
        _value = value
        Invalidate()
    End Sub

    Public Sub Invalidate()
        If _bounds.Width > 0 AndAlso _bounds.Height > 0 AndAlso Not _owner.IsDisposed Then _owner.Invalidate(_bounds)
    End Sub

    Public Function HitTest(p As Point) As Boolean
        Return IsNeeded AndAlso _bounds.Contains(p)
    End Function

#Region "Geometry"

    Private Function Along(p As Point) As Integer
        Return If(_vertical, p.Y - _bounds.Y, p.X - _bounds.X)
    End Function

    Private ReadOnly Property EndPad As Integer
        Get
            Return UiHelper.Dpi(3)
        End Get
    End Property

    Private ReadOnly Property TrackLength As Integer
        Get
            Return Math.Max(0, If(_vertical, _bounds.Height, _bounds.Width) - EndPad * 2)
        End Get
    End Property

    ''' <summary>Thumb start and length along the bar, relative to the bar's start.</summary>
    Private Sub ThumbSpan(ByRef start As Integer, ByRef length As Integer)
        Dim track As Integer = TrackLength
        length = If(_maximum <= 0, track, CInt(track * CDbl(_viewport) / _maximum))
        length = Math.Min(track, Math.Max(UiHelper.Dpi(32), length))
        Dim travel As Integer = track - length
        start = EndPad + If(MaxValue = 0 OrElse travel <= 0, 0, CInt(Math.Round(travel * CDbl(_value) / MaxValue)))
    End Sub

    Private Function CrossRect(start As Integer, length As Integer, thick As Integer) As Rectangle
        ' Hugs the far edge (right / bottom) with a small gap, like modern overlay bars.
        Dim gap As Integer = UiHelper.Dpi(2)
        If _vertical Then
            Return New Rectangle(_bounds.Right - gap - thick, _bounds.Y + start, thick, length)
        End If
        Return New Rectangle(_bounds.X + start, _bounds.Bottom - gap - thick, length, thick)
    End Function

    Private ReadOnly Property ThumbThickness As Integer
        Get
            Return If(_hover OrElse _dragging, UiHelper.Dpi(8), UiHelper.Dpi(5))
        End Get
    End Property

#End Region

#Region "Paint"

    Public Sub Paint(g As Graphics)
        If Not IsNeeded OrElse _bounds.Width <= 0 OrElse _bounds.Height <= 0 Then Return
        Dim oldMode As SmoothingMode = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim thick As Integer = ThumbThickness
        If _hover OrElse _dragging Then
            Dim track As Rectangle = CrossRect(EndPad, TrackLength, thick)
            Using path = UiHelper.RoundedRect(New RectangleF(track.X, track.Y, track.Width, track.Height), thick / 2.0F),
                  b As New SolidBrush(UiTheme.ScrollTrack)
                g.FillPath(b, path)
            End Using
        End If
        Dim start, length As Integer
        ThumbSpan(start, length)
        Dim thumb As Rectangle = CrossRect(start, length, thick)
        Dim color As Color = If(_dragging, UiTheme.ScrollThumbDrag, If(_hoverThumb, UiTheme.ScrollThumbHover, UiTheme.ScrollThumb))
        Using path = UiHelper.RoundedRect(New RectangleF(thumb.X, thumb.Y, thumb.Width, thumb.Height), thick / 2.0F),
              b As New SolidBrush(color)
            g.FillPath(b, path)
        End Using
        g.SmoothingMode = oldMode
    End Sub

#End Region

#Region "Mouse"

    ''' <summary>Returns True when the press was on the bar (the owner then skips its own handling).</summary>
    Public Function MouseDown(e As MouseEventArgs) As Boolean
        If Not HitTest(e.Location) Then Return False
        If e.Button <> MouseButtons.Left Then Return True
        Dim start, length As Integer
        ThumbSpan(start, length)
        Dim pos As Integer = Along(e.Location)
        If pos >= start AndAlso pos < start + length Then
            _dragging = True
            _dragStartPos = pos
            _dragStartValue = _value
        Else
            ' Click on the track: page towards the pointer, repeating while held.
            _repeatPoint = e.Location
            PageStep()
            _repeat.Interval = 300
            _repeat.Start()
        End If
        _owner.Capture = True
        Invalidate()
        Return True
    End Function

    ''' <summary>Returns True while the bar owns the mouse (dragging, or the pointer is over it).</summary>
    Public Function MouseMove(e As MouseEventArgs) As Boolean
        If _dragging Then
            Dim start, length As Integer
            ThumbSpan(start, length)
            Dim travel As Integer = TrackLength - length
            If travel > 0 Then SetValueByUser(_dragStartValue + CInt(Math.Round((Along(e.Location) - _dragStartPos) * CDbl(MaxValue) / travel)))
            Return True
        End If
        If _repeat.Enabled Then
            _repeatPoint = e.Location
            Return True
        End If
        UpdateHover(e.Location)
        Return _hover
    End Function

    ''' <summary>Returns True when the bar had the mouse captured.</summary>
    Public Function MouseUp(e As MouseEventArgs) As Boolean
        Dim had As Boolean = _dragging OrElse _repeat.Enabled
        _dragging = False
        _repeat.Stop()
        If had Then
            _owner.Capture = False
            UpdateHover(e.Location)
            Invalidate()
        End If
        Return had
    End Function

    Public Sub MouseLeave()
        If _dragging OrElse _repeat.Enabled Then Return
        If Not _hover AndAlso Not _hoverThumb Then Return
        _hover = False
        _hoverThumb = False
        Invalidate()
    End Sub

    Private Sub UpdateHover(p As Point)
        Dim hover As Boolean = HitTest(p)
        Dim onThumb As Boolean = False
        If hover Then
            Dim start, length As Integer
            ThumbSpan(start, length)
            Dim pos As Integer = Along(p)
            onThumb = pos >= start AndAlso pos < start + length
        End If
        If hover = _hover AndAlso onThumb = _hoverThumb Then Return
        _hover = hover
        _hoverThumb = onThumb
        Invalidate()
    End Sub

    Private Sub PageStep()
        Dim start, length As Integer
        ThumbSpan(start, length)
        Dim pos As Integer = Along(_repeatPoint)
        Dim pageSize As Integer = Math.Max(1, _viewport - Math.Max(1, _viewport \ 10))
        If pos < start Then
            SetValueByUser(_value - pageSize)
        ElseIf pos >= start + length Then
            SetValueByUser(_value + pageSize)
        Else
            _repeat.Stop()
        End If
    End Sub

    Private Sub SetValueByUser(v As Integer)
        v = Math.Max(0, Math.Min(v, MaxValue))
        If v = _value Then Return
        _value = v
        Invalidate()
        RaiseEvent Scrolled(Me, EventArgs.Empty)
    End Sub

#End Region

    Public Sub Dispose()
        _repeat.Stop()
        _repeat.Dispose()
    End Sub

End Class

''' <summary>
''' A ScrollBarModel in its own small control, for containers whose surface is covered by content
''' (pages, the login pane, text boxes). Never takes focus; the wheel passes on to the parent.
''' </summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public Class ThemedScrollBar
    Inherits Control

    Public ReadOnly Model As ScrollBarModel

    ''' <summary>The user moved the thumb; read Model.Value.</summary>
    Public Event Scrolled As EventHandler

    Public Sub New(vertical As Boolean)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable, False)
        UpdateStyles()
        TabStop = False
        Cursor = Cursors.Default
        AccessibleRole = AccessibleRole.ScrollBar
        Model = New ScrollBarModel(Me, vertical)
        AddHandler Model.Scrolled, Sub(s, e) RaiseEvent Scrolled(Me, EventArgs.Empty)
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        Model.Bounds = ClientRectangle
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(UiHelper.EffectiveBackColor(Me))
        Model.Paint(e.Graphics)
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        Model.MouseDown(e)
        MyBase.OnMouseDown(e)
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        Model.MouseMove(e)
        MyBase.OnMouseMove(e)
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        Model.MouseUp(e)
        MyBase.OnMouseUp(e)
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        Model.MouseLeave()
        MyBase.OnMouseLeave(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then Model.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
