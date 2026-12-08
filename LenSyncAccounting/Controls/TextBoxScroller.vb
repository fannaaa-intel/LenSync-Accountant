Imports System.Runtime.InteropServices

''' <summary>
''' Gives a multiline TextBox the app's slim scroll bar instead of the Windows one. The bar sits inside the
''' box on the right; a matching right margin keeps the text from running under it. Scrolls by lines.
''' </summary>
Public NotInheritable Class TextBoxScroller

    Private Const EM_LINESCROLL As Integer = &HB6
    Private Const EM_GETLINECOUNT As Integer = &HBA
    Private Const EM_GETFIRSTVISIBLELINE As Integer = &HCE
    Private Const EM_SETMARGINS As Integer = &HD3
    Private Const EC_RIGHTMARGIN As Integer = 2

    <DllImport("user32.dll")>
    Private Shared Function SendMessage(hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As IntPtr) As IntPtr
    End Function

    Private ReadOnly _box As TextBox
    Private ReadOnly _bar As New ThemedScrollBar(True)
    Private _wheelRest As Integer

    ''' <summary>Turns off the box's own scroll bars and adds the themed one.</summary>
    Public Shared Function Attach(box As TextBox) As TextBoxScroller
        Return New TextBoxScroller(box)
    End Function

    Private Sub New(box As TextBox)
        _box = box
        box.ScrollBars = ScrollBars.None
        _bar.Visible = False
        box.Controls.Add(_bar)
        AddHandler _bar.Scrolled, Sub(s, e) ScrollToLine(_bar.Model.Value)
        AddHandler box.HandleCreated, Sub(s, e) Refresh(setMargin:=True)
        AddHandler box.FontChanged, Sub(s, e) Refresh(setMargin:=True)
        AddHandler box.TextChanged, Sub(s, e) Refresh()
        AddHandler box.Resize, Sub(s, e) Refresh()
        AddHandler box.KeyUp, Sub(s, e) Refresh()
        AddHandler box.MouseUp, Sub(s, e) Refresh()
        AddHandler box.MouseMove, Sub(s, e) If e.Button <> MouseButtons.None Then Refresh()
        AddHandler box.MouseWheel, AddressOf BoxMouseWheel
        If box.IsHandleCreated Then Refresh(setMargin:=True)
    End Sub

    Private Function Send(msg As Integer, wParam As Integer, lParam As Integer) As Integer
        Return SendMessage(_box.Handle, msg, New IntPtr(wParam), New IntPtr(lParam)).ToInt32()
    End Function

    Private Sub Refresh(Optional setMargin As Boolean = False)
        If Not _box.IsHandleCreated OrElse _box.IsDisposed Then Return
        If setMargin Then Send(EM_SETMARGINS, EC_RIGHTMARGIN, ScrollBarModel.Thickness << 16)
        Dim total As Integer = Send(EM_GETLINECOUNT, 0, 0)
        Dim first As Integer = Send(EM_GETFIRSTVISIBLELINE, 0, 0)
        Dim lineH As Integer = Math.Max(1, _box.Font.Height)
        Dim visible As Integer = Math.Max(1, _box.ClientSize.Height \ lineH)
        Dim t As Integer = ScrollBarModel.Thickness
        _bar.Bounds = New Rectangle(_box.ClientSize.Width - t, 0, t, _box.ClientSize.Height)
        _bar.Model.SetRange(total, visible, first)
        Dim need As Boolean = _bar.Model.IsNeeded
        If _bar.Visible <> need Then _bar.Visible = need
    End Sub

    Private Sub ScrollToLine(line As Integer)
        If Not _box.IsHandleCreated Then Return
        Dim first As Integer = Send(EM_GETFIRSTVISIBLELINE, 0, 0)
        If line <> first Then Send(EM_LINESCROLL, 0, line - first)
        Refresh()
    End Sub

    Private Sub BoxMouseWheel(sender As Object, e As MouseEventArgs)
        If Not _bar.Visible Then Return
        Dim lines As Integer = SystemInformation.MouseWheelScrollLines
        If lines <= 0 Then lines = Math.Max(1, _bar.Model.Viewport - 1)
        _wheelRest += e.Delta
        Dim n As Integer = CInt(Math.Truncate(_wheelRest * CDbl(lines) / 120.0))
        If n <> 0 Then
            _wheelRest -= CInt(Math.Round(n * 120.0 / lines))
            ScrollToLine(_bar.Model.Value - n)
        End If
        Dim h As HandledMouseEventArgs = TryCast(e, HandledMouseEventArgs)
        If h IsNot Nothing Then h.Handled = True
    End Sub

End Class
