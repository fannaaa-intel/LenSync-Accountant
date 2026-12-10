Option Strict On

Imports System.Runtime.InteropServices

''' <summary>
''' Win32 declarations for the custom (borderless) window frame: frmBorderlessWindow and CaptionBar.
''' Keep every new Win32 declaration here, with a short comment.
''' </summary>
Friend NotInheritable Class NativeMethods

    Private Sub New()
    End Sub

#Region "Messages and codes"

    ' Window styles added in CreateParams.
    Public Const WS_MINIMIZEBOX As Integer = &H20000   ' taskbar click minimizes / restores
    Public Const WS_MAXIMIZEBOX As Integer = &H10000   ' Win+Up and drag-to-top snapping
    Public Const WS_SYSMENU As Integer = &H80000       ' system menu (Alt+Space, taskbar right-click)
    Public Const CS_DROPSHADOW As Integer = &H20000    ' class style: soft shadow under the window

    Public Const WM_GETMINMAXINFO As Integer = &H24
    Public Const WM_NCHITTEST As Integer = &H84
    Public Const WM_NCLBUTTONDOWN As Integer = &HA1
    Public Const WM_MOUSEMOVE As Integer = &H200
    Public Const WM_LBUTTONDOWN As Integer = &H201
    Public Const WM_SYSCOMMAND As Integer = &H112

    ' WM_SYSCOMMAND commands (the low 4 bits are used by Windows: mask with &HFFF0).
    Public Const SC_MINIMIZE As Integer = &HF020
    Public Const SC_MAXIMIZE As Integer = &HF030
    Public Const SC_RESTORE As Integer = &HF120

    ' WM_NCHITTEST results.
    Public Const HTCLIENT As Integer = 1
    Public Const HTCAPTION As Integer = 2
    Public Const HTLEFT As Integer = 10
    Public Const HTRIGHT As Integer = 11
    Public Const HTTOP As Integer = 12
    Public Const HTTOPLEFT As Integer = 13
    Public Const HTTOPRIGHT As Integer = 14
    Public Const HTBOTTOM As Integer = 15
    Public Const HTBOTTOMLEFT As Integer = 16
    Public Const HTBOTTOMRIGHT As Integer = 17

    Public Const MONITOR_DEFAULTTONEAREST As Integer = 2

    ' Windows 11 rounded corners (DwmSetWindowAttribute).
    Public Const DWMWA_WINDOW_CORNER_PREFERENCE As Integer = 33
    Public Const DWMWCP_ROUND As Integer = 2

#End Region

#Region "Structures"

    <StructLayout(LayoutKind.Sequential)>
    Public Structure POINTAPI
        Public X As Integer
        Public Y As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Public Structure RECT
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    ''' <summary>Sizes Windows asks for in WM_GETMINMAXINFO (maximized size / position, tracking limits).</summary>
    <StructLayout(LayoutKind.Sequential)>
    Public Structure MINMAXINFO
        Public ptReserved As POINTAPI
        Public ptMaxSize As POINTAPI
        Public ptMaxPosition As POINTAPI
        Public ptMinTrackSize As POINTAPI
        Public ptMaxTrackSize As POINTAPI
    End Structure

    ''' <summary>A monitor's full rectangle and its working area (without the taskbar).</summary>
    <StructLayout(LayoutKind.Sequential)>
    Public Structure MONITORINFO
        Public cbSize As Integer
        Public rcMonitor As RECT
        Public rcWork As RECT
        Public dwFlags As Integer
    End Structure

#End Region

#Region "Functions"

    ''' <summary>Lets the mouse go so Windows can start its own move / size loop.</summary>
    <DllImport("user32.dll")>
    Public Shared Function ReleaseCapture() As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function

    ''' <summary>Used to send WM_NCLBUTTONDOWN (start a move or edge resize) and WM_SYSCOMMAND.</summary>
    <DllImport("user32.dll")>
    Public Shared Function SendMessage(hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
    End Function

    ''' <summary>The monitor the window is on (nearest one if it is between monitors).</summary>
    <DllImport("user32.dll")>
    Public Shared Function MonitorFromWindow(hWnd As IntPtr, flags As Integer) As IntPtr
    End Function

    ''' <summary>A monitor's rectangle and working area.</summary>
    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Public Shared Function GetMonitorInfo(hMonitor As IntPtr, ByRef info As MONITORINFO) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function

    ''' <summary>Window attributes such as the Windows 11 corner style. Missing / ignored on older Windows.</summary>
    <DllImport("dwmapi.dll")>
    Public Shared Function DwmSetWindowAttribute(hWnd As IntPtr, attribute As Integer, ByRef value As Integer, size As Integer) As Integer
    End Function

#End Region

#Region "Helpers"

    ''' <summary>Signed x from a mouse lParam. Screen coordinates are negative on monitors left of the main one.</summary>
    Public Shared Function SignedLoWord(lParam As IntPtr) As Integer
        Dim v As Integer = CInt(lParam.ToInt64() And &HFFFFL)
        Return If(v > &H7FFF, v - &H10000, v)
    End Function

    ''' <summary>Signed y from a mouse lParam.</summary>
    Public Shared Function SignedHiWord(lParam As IntPtr) As Integer
        Dim v As Integer = CInt((lParam.ToInt64() >> 16) And &HFFFFL)
        Return If(v > &H7FFF, v - &H10000, v)
    End Function

#End Region

End Class
