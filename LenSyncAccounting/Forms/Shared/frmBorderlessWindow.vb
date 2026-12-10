Option Strict On

Imports System.Runtime.InteropServices
Imports System.Threading

''' <summary>
''' Base for MAIN windows with the custom frame: no Windows title bar, a slim CaptionBar with the window
''' buttons at the top of the content area, and everything the native frame used to do:
''' - taskbar click minimizes / restores, Win+Up / Win+Down, Aero Snap (WS_MINIMIZEBOX, WS_MAXIMIZEBOX, WS_SYSMENU);
''' - maximize fills the working area of the window's own monitor (WM_GETMINMAXINFO);
''' - resize from a 6 px band on every edge and corner, also where child controls cover the edge (IMessageFilter);
''' - Windows 11 rounded corners and a drop shadow;
''' - Close / Alt+F4 asks "Are you sure you want to exit?" (not on logout), then ends the app.
''' Converting a form = change its Inherits from frmBaseWindow to frmBorderlessWindow.
''' The login and the pop-up dialogs keep their normal frames.
''' </summary>
Public Class frmBorderlessWindow
    Inherits frmBaseWindow
    Implements IMessageFilter

    Private Const ResizeBand96 As Integer = 6
    Private Const WM_ENTERSIZEMOVE As Integer = &H231
    Private Const WM_EXITSIZEMOVE As Integer = &H232
    Private Const WM_LBUTTONDBLCLK As Integer = &H203

    Private ReadOnly _caption As New CaptionBar()
    Private _lastState As FormWindowState
    Private _inSizeMove As Boolean
    Private _filterAdded As Boolean
    Private _exitConfirmed As Boolean
    Private _cornerResult As Integer = -1

    ''' <summary>Raised whenever WindowState really changes (button, double-click, snap, Win+Up/Down, taskbar).</summary>
    Public Event WindowStateChanged As EventHandler

    ''' <summary>False = closing never asks "Are you sure you want to exit?".</summary>
    Public Property ConfirmExitOnClose As Boolean = True

    ''' <summary>The caption strip with the window buttons.</summary>
    Public ReadOnly Property CaptionStrip As CaptionBar
        Get
            Return _caption
        End Get
    End Property

    ''' <summary>HRESULT of the Windows 11 corner request: 0 = rounded corners applied; anything else = square (Windows 10).</summary>
    Public ReadOnly Property CornerPreferenceResult As Integer
        Get
            Return _cornerResult
        End Get
    End Property

    Public Sub New()
        SuspendLayout()
        FormBorderStyle = FormBorderStyle.None
        DoubleBuffered = True
        _lastState = WindowState
        Controls.Add(_caption)
        ResumeLayout(False)
    End Sub

    Protected Overrides ReadOnly Property CreateParams As CreateParams
        Get
            Dim cp As CreateParams = MyBase.CreateParams
            cp.Style = cp.Style Or NativeMethods.WS_MINIMIZEBOX Or NativeMethods.WS_MAXIMIZEBOX Or NativeMethods.WS_SYSMENU
            cp.ClassStyle = cp.ClassStyle Or NativeMethods.CS_DROPSHADOW
            Return cp
        End Get
    End Property

#Region "Caption strip placement"

    ''' <summary>
    ''' Keeps the caption strip docked after the Left/Right panels (sidebar) and before the Fill panel, so it runs
    ''' across the top of the content area only. Docking goes from the last child to the first.
    ''' </summary>
    Protected Overrides Sub OnControlAdded(e As ControlEventArgs)
        MyBase.OnControlAdded(e)
        ArrangeCaption()
    End Sub

    Private Sub ArrangeCaption()
        If Not Controls.Contains(_caption) Then Return
        Dim fillIndex As Integer = -1
        For i As Integer = 0 To Controls.Count - 1
            If Controls(i) IsNot _caption AndAlso Controls(i).Dock = DockStyle.Fill Then
                fillIndex = i
                Exit For
            End If
        Next
        If fillIndex < 0 Then Return
        Dim captionIndex As Integer = Controls.GetChildIndex(_caption)
        Dim target As Integer = If(captionIndex < fillIndex, fillIndex, fillIndex + 1)
        If captionIndex <> target Then Controls.SetChildIndex(_caption, target)
    End Sub

#End Region

#Region "Window commands"

    ''' <summary>Starts a native move (Aero Snap, drag-to-top, shake) as if the title bar was grabbed.</summary>
    Public Sub BeginWindowDrag()
        NativeMethods.ReleaseCapture()
        NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, New IntPtr(NativeMethods.HTCAPTION), IntPtr.Zero)
    End Sub

    Public Sub ToggleMaximize()
        WindowState = If(WindowState = FormWindowState.Maximized, FormWindowState.Normal, FormWindowState.Maximized)
    End Sub

    Public Sub MinimizeWindow()
        WindowState = FormWindowState.Minimized
    End Sub

    ''' <summary>
    ''' Extra drag areas on child controls (e.g. the sidebar's logo row). Return True when a left click at
    ''' clientPoint (in target's coordinates) should drag the window; a double-click there toggles maximize.
    ''' </summary>
    Protected Overridable Function IsDragArea(target As Control, clientPoint As Point) As Boolean
        Return False
    End Function

#End Region

#Region "State, restore size, corners"

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Try
            Dim pref As Integer = NativeMethods.DWMWCP_ROUND
            _cornerResult = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, pref, 4)
        Catch ex As Exception
            ' dwmapi missing or too old: square corners.
            _cornerResult = -1
        End Try
        If Not _filterAdded Then
            Application.AddMessageFilter(Me)
            _filterAdded = True
        End If
    End Sub

    Protected Overrides Sub OnHandleDestroyed(e As EventArgs)
        If _filterAdded Then
            Application.RemoveMessageFilter(Me)
            _filterAdded = False
        End If
        MyBase.OnHandleDestroyed(e)
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        ' frmBaseWindow's constructor can auto-scale (and resize) before this class's fields exist.
        If _caption Is Nothing OrElse WindowState = _lastState Then Return
        _lastState = WindowState
        ' WinForms re-applies its remembered restore size right after OnResize, so fix the size afterwards.
        If WindowState = FormWindowState.Normal AndAlso Not _inSizeMove AndAlso IsHandleCreated Then
            BeginInvoke(New Action(AddressOf FitRestoredBounds))
        End If
        RaiseEvent WindowStateChanged(Me, EventArgs.Empty)
        _caption.Invalidate()
    End Sub

    ''' <summary>Restore Down: a restored size that doesn't fit the working area becomes 85% of it, centered.</summary>
    Private Sub FitRestoredBounds()
        If IsDisposed OrElse WindowState <> FormWindowState.Normal Then Return
        Dim area As Rectangle = Screen.FromHandle(Handle).WorkingArea
        If Width > area.Width OrElse Height > area.Height Then
            Dim w As Integer = Math.Max(MinimumSize.Width, CInt(area.Width * 0.85))
            Dim h As Integer = Math.Max(MinimumSize.Height, CInt(area.Height * 0.85))
            Bounds = New Rectangle(area.Left + (area.Width - w) \ 2, area.Top + (area.Height - h) \ 2, w, h)
        ElseIf Not area.Contains(Bounds) Then
            ' Fits, but hangs off the screen: slide it back in.
            Location = New Point(Math.Min(Math.Max(Left, area.Left), area.Right - Width),
                                 Math.Min(Math.Max(Top, area.Top), area.Bottom - Height))
        End If
    End Sub

#End Region

#Region "Window messages"

    Protected Overrides Sub WndProc(ByRef m As Message)
        Select Case m.Msg
            Case NativeMethods.WM_NCHITTEST
                MyBase.WndProc(m)
                If m.Result.ToInt64() = NativeMethods.HTCLIENT Then
                    ' Signed values: a monitor left of / above the main one gives negative coordinates.
                    Dim screenPt As New Point(NativeMethods.SignedLoWord(m.LParam), NativeMethods.SignedHiWord(m.LParam))
                    Dim hit As Integer = EdgeHitTest(PointToClient(screenPt))
                    If hit <> NativeMethods.HTCLIENT Then m.Result = New IntPtr(hit)
                End If
                Return
            Case NativeMethods.WM_GETMINMAXINFO
                MyBase.WndProc(m)
                ApplyWorkingAreaMaximize(m.LParam)
                Return
            Case WM_ENTERSIZEMOVE
                _inSizeMove = True
            Case WM_EXITSIZEMOVE
                _inSizeMove = False
        End Select
        MyBase.WndProc(m)
    End Sub

    ''' <summary>Maximized = the working area (taskbar left visible) of the monitor the window is on.</summary>
    Private Sub ApplyWorkingAreaMaximize(lParam As IntPtr)
        Dim monitor As IntPtr = NativeMethods.MonitorFromWindow(Handle, NativeMethods.MONITOR_DEFAULTTONEAREST)
        If monitor = IntPtr.Zero Then Return
        Dim info As New NativeMethods.MONITORINFO With {.cbSize = Marshal.SizeOf(GetType(NativeMethods.MONITORINFO))}
        If Not NativeMethods.GetMonitorInfo(monitor, info) Then Return
        Dim mmi As NativeMethods.MINMAXINFO = Marshal.PtrToStructure(Of NativeMethods.MINMAXINFO)(lParam)
        Dim work As NativeMethods.RECT = info.rcWork
        Dim full As NativeMethods.RECT = info.rcMonitor
        mmi.ptMaxPosition.X = work.Left - full.Left
        mmi.ptMaxPosition.Y = work.Top - full.Top
        mmi.ptMaxSize.X = work.Right - work.Left
        mmi.ptMaxSize.Y = work.Bottom - work.Top
        mmi.ptMaxTrackSize.X = Math.Max(mmi.ptMaxTrackSize.X, mmi.ptMaxSize.X)
        mmi.ptMaxTrackSize.Y = Math.Max(mmi.ptMaxTrackSize.Y, mmi.ptMaxSize.Y)
        Marshal.StructureToPtr(mmi, lParam, False)
    End Sub

    ''' <summary>Edge / corner hit code for a point in client coordinates; HTCLIENT inside, or when not Normal.</summary>
    Private Function EdgeHitTest(p As Point) As Integer
        If WindowState <> FormWindowState.Normal Then Return NativeMethods.HTCLIENT
        Dim band As Integer = UiHelper.Dpi(ResizeBand96)
        Dim w As Integer = ClientSize.Width
        Dim h As Integer = ClientSize.Height
        If p.X < 0 OrElse p.Y < 0 OrElse p.X >= w OrElse p.Y >= h Then Return NativeMethods.HTCLIENT
        Dim l As Boolean = p.X < band
        Dim r As Boolean = p.X >= w - band
        Dim t As Boolean = p.Y < band
        Dim b As Boolean = p.Y >= h - band
        If t AndAlso l Then Return NativeMethods.HTTOPLEFT
        If t AndAlso r Then Return NativeMethods.HTTOPRIGHT
        If b AndAlso l Then Return NativeMethods.HTBOTTOMLEFT
        If b AndAlso r Then Return NativeMethods.HTBOTTOMRIGHT
        If l Then Return NativeMethods.HTLEFT
        If r Then Return NativeMethods.HTRIGHT
        If t Then Return NativeMethods.HTTOP
        If b Then Return NativeMethods.HTBOTTOM
        Return NativeMethods.HTCLIENT
    End Function

    Private Shared Function CursorFor(hit As Integer) As Cursor
        Select Case hit
            Case NativeMethods.HTLEFT, NativeMethods.HTRIGHT : Return Cursors.SizeWE
            Case NativeMethods.HTTOP, NativeMethods.HTBOTTOM : Return Cursors.SizeNS
            Case NativeMethods.HTTOPLEFT, NativeMethods.HTBOTTOMRIGHT : Return Cursors.SizeNWSE
            Case Else : Return Cursors.SizeNESW
        End Select
    End Function

    ''' <summary>
    ''' Child controls (sidebar, screens) cover the window's edges, so WM_NCHITTEST never reaches the form there.
    ''' Mouse messages to this window's children: show the resize cursor in the edge band and start a native resize
    ''' on a click there; clicks on IsDragArea move the window.
    ''' </summary>
    Private Function PreFilterMessage(ByRef m As Message) As Boolean Implements IMessageFilter.PreFilterMessage
        If m.Msg <> NativeMethods.WM_MOUSEMOVE AndAlso m.Msg <> NativeMethods.WM_LBUTTONDOWN AndAlso m.Msg <> WM_LBUTTONDBLCLK Then Return False
        If m.HWnd = IntPtr.Zero OrElse m.HWnd = Handle OrElse IsDisposed Then Return False
        Dim target As Control = Control.FromChildHandle(m.HWnd)
        If target Is Nothing OrElse target Is Me OrElse target.FindForm() IsNot Me Then Return False

        Dim screenPt As Point = Control.MousePosition
        Dim hit As Integer = EdgeHitTest(PointToClient(screenPt))
        If hit <> NativeMethods.HTCLIENT Then
            System.Windows.Forms.Cursor.Current = CursorFor(hit)
            If m.Msg = NativeMethods.WM_MOUSEMOVE Then Return False
            NativeMethods.ReleaseCapture()
            NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, New IntPtr(hit), IntPtr.Zero)
            Return True
        End If

        If m.Msg <> NativeMethods.WM_MOUSEMOVE AndAlso IsDragArea(target, target.PointToClient(screenPt)) Then
            If m.Msg = WM_LBUTTONDBLCLK Then ToggleMaximize() Else BeginWindowDrag()
            Return True
        End If
        Return False
    End Function

#End Region

#Region "Closing"

    ''' <summary>
    ''' True when this close is a logout (no exit question). Default: a login form is visible.
    ''' Override when the login is shown only after this window has closed.
    ''' </summary>
    Protected Overridable Function IsLogoutClose() As Boolean
        For Each f As Form In Application.OpenForms
            If f IsNot Me AndAlso f.Visible AndAlso TypeOf f Is frmLogin Then Return True
        Next
        Return False
    End Function

    ''' <summary>
    ''' Asks before the form's own FormClosing handlers run, so "Cancel" leaves them (and the session) untouched.
    ''' </summary>
    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If e.CloseReason = CloseReason.UserClosing AndAlso Not e.Cancel AndAlso ConfirmExitOnClose AndAlso
           Not _exitConfirmed AndAlso Not IsLogoutClose() Then
            If Not frmMessage.Confirm(Me, "Exit " & AppInfo.ProductName, "Are you sure you want to exit?", "Exit", "Cancel") Then
                e.Cancel = True
                Return
            End If
            _exitConfirmed = True
        End If
        MyBase.OnFormClosing(e)
        If e.Cancel Then _exitConfirmed = False
    End Sub

    ''' <summary>
    ''' After a confirmed exit: record the logout, clear the session and end the app (a hidden login form
    ''' would otherwise keep the process running).
    ''' </summary>
    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        Dim exitApp As Boolean = _exitConfirmed
        _exitConfirmed = False
        If exitApp Then AuthService.Logout(LogoutKind.AppClosed)   ' no-op when already recorded
        MyBase.OnFormClosed(e)
        If exitApp Then
            ' Posted: this form is still in Application.OpenForms here, and Exit would raise FormClosed on it again.
            Dim ui As SynchronizationContext = SynchronizationContext.Current
            If ui IsNot Nothing Then
                ui.Post(Sub(state) Application.Exit(), Nothing)
            Else
                Application.Exit()
            End If
        End If
    End Sub

#End Region

End Class
