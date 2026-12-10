Option Strict On

''' <summary>
''' The slim caption strip of a frmBorderlessWindow: page-background fill, a thin divider, then the window
''' buttons (minimize, maximize / restore, close) at the far right, drawn with the icon font.
''' Empty space drags the window (Aero Snap works) and a double-click toggles maximize.
''' No logo or app name here: the sidebar already shows them.
''' </summary>
Public Class CaptionBar
    Inherits Control

    Public Const Height96 As Integer = 36
    Private Const ButtonWidth96 As Integer = 46
    Private Const DividerGap96 As Integer = 8

    Private Enum CaptionButton
        None = -1
        Minimize = 0
        Maximize = 1
        Close = 2
    End Enum

    Private _hot As CaptionButton = CaptionButton.None
    Private _pressed As CaptionButton = CaptionButton.None
    Private _window As frmBorderlessWindow
    Private ReadOnly tips As New ToolTip()
    Private _tipFor As CaptionButton = CaptionButton.None

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable Or ControlStyles.StandardDoubleClick, False)
        BackColor = UiTheme.CaptionBackground
        Dock = DockStyle.Top
        Height = UiHelper.Dpi(Height96)
        TabStop = False
        AccessibleRole = AccessibleRole.TitleBar
        AccessibleName = "Window caption"
    End Sub

    Protected Overrides Sub OnParentChanged(e As EventArgs)
        MyBase.OnParentChanged(e)
        If _window IsNot Nothing Then RemoveHandler _window.WindowStateChanged, AddressOf OnWindowStateChanged
        _window = TryCast(FindForm(), frmBorderlessWindow)
        If _window IsNot Nothing Then AddHandler _window.WindowStateChanged, AddressOf OnWindowStateChanged
    End Sub

    Private Sub OnWindowStateChanged(sender As Object, e As EventArgs)
        ' Minimizing from the button never sends MouseLeave: clear the hover so it isn't stuck on return.
        _hot = CaptionButton.None
        _pressed = CaptionButton.None
        Invalidate()
    End Sub

#Region "Geometry"

    Private ReadOnly Property ButtonWidth As Integer
        Get
            Return UiHelper.Dpi(ButtonWidth96)
        End Get
    End Property

    Private Function ButtonBounds(b As CaptionButton) As Rectangle
        Dim w As Integer = ButtonWidth
        Dim x As Integer = ClientSize.Width - w * (3 - CInt(b))
        Return New Rectangle(x, 0, w, ClientSize.Height)
    End Function

    Private Function ButtonAt(p As Point) As CaptionButton
        For Each b In {CaptionButton.Minimize, CaptionButton.Maximize, CaptionButton.Close}
            If ButtonBounds(b).Contains(p) Then Return b
        Next
        Return CaptionButton.None
    End Function

    Private ReadOnly Property IsMaximized As Boolean
        Get
            Return _window IsNot Nothing AndAlso _window.WindowState = FormWindowState.Maximized
        End Get
    End Property

#End Region

#Region "Painting"

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiTheme.CaptionBackground)

        Dim firstX As Integer = ButtonBounds(CaptionButton.Minimize).Left
        Dim dividerX As Integer = firstX - UiHelper.Dpi(DividerGap96)
        Dim inset As Integer = UiHelper.Dpi(10)
        Using p As New Pen(UiTheme.CaptionDivider, 1.0F)
            g.DrawLine(p, dividerX, inset, dividerX, ClientSize.Height - inset)
        End Using

        DrawButton(g, CaptionButton.Minimize, Icons.ChromeMinimize)
        DrawButton(g, CaptionButton.Maximize, If(IsMaximized, Icons.ChromeRestore, Icons.ChromeMaximize))
        DrawButton(g, CaptionButton.Close, Icons.Close)
    End Sub

    Private Sub DrawButton(g As Graphics, b As CaptionButton, glyph As String)
        Dim r As Rectangle = ButtonBounds(b)
        Dim isClose As Boolean = b = CaptionButton.Close
        Dim pressed As Boolean = _pressed = b AndAlso _hot = b
        Dim hot As Boolean = _hot = b AndAlso (_pressed = CaptionButton.None OrElse pressed)
        Dim fill As Color = Color.Empty
        If pressed Then
            fill = If(isClose, UiTheme.CaptionClosePressed, UiTheme.CaptionButtonPressed)
        ElseIf hot Then
            fill = If(isClose, UiTheme.CaptionCloseHover, UiTheme.CaptionButtonHover)
        End If
        If fill <> Color.Empty Then
            Using br As New SolidBrush(fill)
                g.FillRectangle(br, r)
            End Using
        End If
        Dim glyphColor As Color = If(isClose AndAlso (hot OrElse pressed), UiTheme.CaptionCloseGlyph, UiTheme.CaptionGlyph)
        Icons.Draw(g, glyph, UiTheme.FontIconCaption, glyphColor, r)
    End Sub

#End Region

#Region "Mouse"

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        SetHot(ButtonAt(e.Location))
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        SetHot(CaptionButton.None)
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button <> MouseButtons.Left OrElse _window Is Nothing Then Return
        Dim b As CaptionButton = ButtonAt(e.Location)
        If b <> CaptionButton.None Then
            _pressed = b
            Invalidate()
        ElseIf e.Clicks >= 2 Then
            _window.ToggleMaximize()
        Else
            _window.BeginWindowDrag()
        End If
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        MyBase.OnMouseUp(e)
        Dim b As CaptionButton = _pressed
        _pressed = CaptionButton.None
        Invalidate()
        If b = CaptionButton.None OrElse e.Button <> MouseButtons.Left OrElse ButtonAt(e.Location) <> b OrElse _window Is Nothing Then Return
        Select Case b
            Case CaptionButton.Minimize
                _window.MinimizeWindow()
            Case CaptionButton.Maximize
                _window.ToggleMaximize()
            Case CaptionButton.Close
                _window.Close()
        End Select
    End Sub

    Private Sub SetHot(b As CaptionButton)
        If _hot = b Then Return
        _hot = b
        Invalidate()
        If b <> _tipFor Then
            _tipFor = b
            Select Case b
                Case CaptionButton.Minimize : tips.SetToolTip(Me, "Minimize")
                Case CaptionButton.Maximize : tips.SetToolTip(Me, If(IsMaximized, "Restore Down", "Maximize"))
                Case CaptionButton.Close : tips.SetToolTip(Me, "Close")
                Case Else : tips.SetToolTip(Me, Nothing)
            End Select
        End If
    End Sub

#End Region

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            If _window IsNot Nothing Then RemoveHandler _window.WindowStateChanged, AddressOf OnWindowStateChanged
            tips.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

End Class
