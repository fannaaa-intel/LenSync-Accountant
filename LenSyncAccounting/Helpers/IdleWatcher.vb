''' <summary>
''' Auto-logout: watches keyboard and mouse input to this app (IMessageFilter) and raises TimedOut once
''' nothing has happened for the given number of minutes (studio_settings.auto_logout_minutes; 0 = never).
''' Input in other programs does not count as activity in LenSync.
''' </summary>
Public NotInheritable Class IdleWatcher
    Implements IMessageFilter, IDisposable

    Private Const WM_KEYDOWN As Integer = &H100
    Private Const WM_SYSKEYDOWN As Integer = &H104
    Private Const WM_MOUSEMOVE As Integer = &H200
    Private Const WM_LBUTTONDOWN As Integer = &H201
    Private Const WM_RBUTTONDOWN As Integer = &H204
    Private Const WM_MBUTTONDOWN As Integer = &H207
    Private Const WM_MOUSEWHEEL As Integer = &H20A
    Private Const WM_NCLBUTTONDOWN As Integer = &HA1

    Private ReadOnly _timer As New Timer With {.Interval = 5000}
    Private _minutes As Integer
    Private _lastInput As DateTime = DateTime.UtcNow
    Private _lastMouse As Point
    Private _fired As Boolean
    Private _installed As Boolean

    Public Event TimedOut As EventHandler

    Public Sub New()
        AddHandler _timer.Tick, AddressOf CheckIdle
    End Sub

    ''' <summary>Minutes without input before TimedOut; 0 or less turns auto-logout off.</summary>
    Public Property Minutes As Integer
        Get
            Return _minutes
        End Get
        Set(value As Integer)
            _minutes = Math.Max(0, value)
            _lastInput = DateTime.UtcNow
            _timer.Enabled = _installed AndAlso _minutes > 0
        End Set
    End Property

    Public Sub Start()
        If _installed Then Return
        Application.AddMessageFilter(Me)
        _installed = True
        _lastInput = DateTime.UtcNow
        _timer.Enabled = _minutes > 0
    End Sub

    Public Sub [Stop]()
        _timer.Enabled = False
        If _installed Then Application.RemoveMessageFilter(Me)
        _installed = False
    End Sub

    Public Function PreFilterMessage(ByRef m As Message) As Boolean Implements IMessageFilter.PreFilterMessage
        Select Case m.Msg
            Case WM_MOUSEMOVE
                ' Windows sends WM_MOUSEMOVE without real movement (e.g. when a window appears); ignore those.
                Dim p As Point = Cursor.Position
                If p <> _lastMouse Then
                    _lastMouse = p
                    _lastInput = DateTime.UtcNow
                End If
            Case WM_KEYDOWN, WM_SYSKEYDOWN, WM_LBUTTONDOWN, WM_RBUTTONDOWN, WM_MBUTTONDOWN, WM_MOUSEWHEEL, WM_NCLBUTTONDOWN
                _lastInput = DateTime.UtcNow
        End Select
        Return False   ' never swallow input
    End Function

    Private Sub CheckIdle(sender As Object, e As EventArgs)
        If _fired OrElse _minutes <= 0 Then Return
        If (DateTime.UtcNow - _lastInput).TotalMinutes >= _minutes Then
            _fired = True
            [Stop]()
            RaiseEvent TimedOut(Me, EventArgs.Empty)
        End If
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        [Stop]()
        _timer.Dispose()
    End Sub

End Class
