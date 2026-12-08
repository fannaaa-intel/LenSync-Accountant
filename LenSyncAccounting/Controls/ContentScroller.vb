''' <summary>
''' Scrolls a container's children with the app's slim overlay bars, in place of AutoScroll and its wide
''' Windows bars. The bars float over the container's right / bottom edge (inside the page padding), so
''' they take no width from the content.
''' The owner lays its children out at unscrolled positions, then calls ContentArranged(extent); the
''' scroller shifts them by the current scroll offset. The mouse wheel anywhere inside scrolls it (Shift +
''' wheel scrolls sideways), and keyboard focus moving to a hidden control brings that control into view.
''' </summary>
Public NotInheritable Class ContentScroller

    Private ReadOnly _host As Control
    Private ReadOnly _v As New ThemedScrollBar(True)
    Private ReadOnly _h As New ThemedScrollBar(False)
    Private _extent As Size
    Private _offset As Point
    Private _applied As Point
    Private _wheelRest As Integer

    Public Sub New(host As Control)
        _host = host
        For Each bar In {_v, _h}
            bar.Visible = False
            host.Controls.Add(bar)
        Next
        AddHandler _v.Scrolled, Sub(s, e) ScrollTo(_offset.X, _v.Model.Value)
        AddHandler _h.Scrolled, Sub(s, e) ScrollTo(_h.Model.Value, _offset.Y)
        AddHandler host.MouseWheel, AddressOf HostMouseWheel
        AddHandler host.Resize, Sub(s, e) ClampAndApply()
        AddHandler host.ControlAdded,
            Sub(s, e)
                If Owns(e.Control) Then Return
                HookFocus(e.Control)
                _v.BringToFront()
                _h.BringToFront()
            End Sub
        For Each c As Control In host.Controls
            HookFocus(c)
        Next
    End Sub

    ''' <summary>True for the scroller's own bars (skip them when clearing or walking the container's children).</summary>
    Public Function Owns(c As Control) As Boolean
        Return c Is _v OrElse c Is _h
    End Function

    ''' <summary>Current scroll position in pixels (0,0 = top left).</summary>
    Public ReadOnly Property Offset As Point
        Get
            Return _offset
        End Get
    End Property

    ''' <summary>
    ''' Call after placing every child at its unscrolled position. extent = the size of the content;
    ''' larger than the container's client area, the bars appear.
    ''' </summary>
    Public Sub ContentArranged(extent As Size)
        _extent = extent
        _applied = Point.Empty
        ClampAndApply()
    End Sub

    Public Sub ScrollTo(x As Integer, y As Integer)
        _offset = New Point(x, y)
        ClampAndApply()
    End Sub

    Private Sub ClampAndApply()
        If _host.IsDisposed Then Return
        Dim view As Size = _host.ClientSize
        Dim maxX As Integer = Math.Max(0, _extent.Width - view.Width)
        Dim maxY As Integer = Math.Max(0, _extent.Height - view.Height)
        _offset = New Point(Math.Max(0, Math.Min(_offset.X, maxX)), Math.Max(0, Math.Min(_offset.Y, maxY)))
        If _offset <> _applied Then
            Dim dx As Integer = _applied.X - _offset.X
            Dim dy As Integer = _applied.Y - _offset.Y
            _host.SuspendLayout()
            For Each c As Control In _host.Controls.Cast(Of Control)().ToList()
                If Owns(c) Then Continue For
                c.Location = New Point(c.Left + dx, c.Top + dy)
            Next
            _host.ResumeLayout(False)
            _applied = _offset
        End If
        UpdateBars(view)
    End Sub

    Private Sub UpdateBars(view As Size)
        Dim t As Integer = ScrollBarModel.Thickness
        Dim needV As Boolean = _extent.Height > view.Height
        Dim needH As Boolean = _extent.Width > view.Width
        If needV Then
            _v.Bounds = New Rectangle(view.Width - t, 0, t, Math.Max(0, view.Height - If(needH, t, 0)))
            _v.Model.SetRange(_extent.Height, view.Height, _offset.Y)
        End If
        If needH Then
            _h.Bounds = New Rectangle(0, view.Height - t, Math.Max(0, view.Width - If(needV, t, 0)), t)
            _h.Model.SetRange(_extent.Width, view.Width, _offset.X)
        End If
        If _v.Visible <> needV Then _v.Visible = needV
        If _h.Visible <> needH Then _h.Visible = needH
    End Sub

    Private Sub HostMouseWheel(sender As Object, e As MouseEventArgs)
        Dim canV As Boolean = _v.Visible
        Dim canH As Boolean = _h.Visible
        If Not canV AndAlso Not canH Then Return
        Dim sideways As Boolean = Not canV OrElse ((Control.ModifierKeys And Keys.Shift) = Keys.Shift AndAlso canH)
        ' Precision touchpads send small deltas: keep the remainder so slow scrolling still moves.
        Dim lines As Integer = SystemInformation.MouseWheelScrollLines
        Dim stepPx As Integer = If(lines <= 0, If(sideways, _host.ClientSize.Width, _host.ClientSize.Height) * 9 \ 10, lines * UiHelper.Dpi(20))
        _wheelRest += e.Delta
        Dim px As Integer = CInt(Math.Truncate(_wheelRest * CDbl(stepPx) / 120.0))
        If px = 0 Then
            MarkHandled(e)
            Return
        End If
        _wheelRest -= CInt(Math.Round(px * 120.0 / stepPx))
        If sideways Then
            ScrollTo(_offset.X - px, _offset.Y)
        Else
            ScrollTo(_offset.X, _offset.Y - px)
        End If
        MarkHandled(e)
    End Sub

    Private Shared Sub MarkHandled(e As MouseEventArgs)
        Dim h As HandledMouseEventArgs = TryCast(e, HandledMouseEventArgs)
        If h IsNot Nothing Then h.Handled = True
    End Sub

#Region "Focus into view"

    Private Sub HookFocus(c As Control)
        If Owns(c) OrElse TypeOf c Is ThemedScrollBar Then Return
        RemoveHandler c.GotFocus, AddressOf ChildGotFocus
        AddHandler c.GotFocus, AddressOf ChildGotFocus
        RemoveHandler c.ControlAdded, AddressOf ChildControlAdded
        AddHandler c.ControlAdded, AddressOf ChildControlAdded
        For Each child As Control In c.Controls
            HookFocus(child)
        Next
    End Sub

    Private Sub ChildControlAdded(sender As Object, e As ControlEventArgs)
        HookFocus(e.Control)
    End Sub

    ''' <summary>Tab / arrow keys reached a control that is scrolled out of sight: bring it in. Clicks never scroll.</summary>
    Private Sub ChildGotFocus(sender As Object, e As EventArgs)
        If Control.MouseButtons <> MouseButtons.None Then Return
        If Not _v.Visible AndAlso Not _h.Visible Then Return
        Dim c As Control = DirectCast(sender, Control)
        If c.Parent Is Nothing OrElse Not _host.IsHandleCreated Then Return
        Dim r As Rectangle = _host.RectangleToClient(c.Parent.RectangleToScreen(c.Bounds))
        Dim view As Size = _host.ClientSize
        Dim margin As Integer = UiHelper.Dpi(12)
        Dim x As Integer = _offset.X
        Dim y As Integer = _offset.Y
        If r.Top < 0 Then
            y += r.Top - margin
        ElseIf r.Bottom > view.Height Then
            y += Math.Min(r.Bottom - view.Height + margin, r.Top - margin)
        End If
        If r.Left < 0 Then
            x += r.Left - margin
        ElseIf r.Right > view.Width Then
            x += Math.Min(r.Right - view.Width + margin, r.Left - margin)
        End If
        If x <> _offset.X OrElse y <> _offset.Y Then ScrollTo(x, y)
    End Sub

#End Region

End Class
