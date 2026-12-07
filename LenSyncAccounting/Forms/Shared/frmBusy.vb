''' <summary>
''' Small modal "working…" card: runs work on a worker thread while the window stays responsive (it
''' repaints, a gold bar moves), then closes itself. frmBusy.Run returns the work's exception, or Nothing.
''' Esc and the close box are disabled: the work can't be abandoned half way.
''' </summary>
Public Class frmBusy
    Inherits frmBaseDialog

    Private ReadOnly _work As Action
    Private ReadOnly _message As String
    Private ReadOnly _tick As New Timer() With {.Interval = 30}
    Private _phase As Single
    Private _error As Exception
    Private _done As Boolean

    Private Sub New(message As String, work As Action)
        _message = message
        _work = work
        AutoScaleMode = AutoScaleMode.None
        ControlBox = False
        FormBorderStyle = FormBorderStyle.FixedDialog
        Text = AppInfo.ProductName
        ClientSize = New Size(UiHelper.Dpi(380), UiHelper.Dpi(112))
        AddHandler _tick.Tick,
            Sub()
                _phase = (_phase + 0.018F) Mod 1.0F
                Invalidate()
            End Sub
    End Sub

    ''' <summary>Runs work off the UI thread behind a modal busy card; returns its exception or Nothing.</summary>
    Public Shared Function Run(owner As IWin32Window, message As String, work As Action) As Exception
        Using dlg As New frmBusy(message, work)
            If owner Is Nothing Then dlg.StartPosition = FormStartPosition.CenterScreen
            dlg.ShowDialog(owner)
            Return dlg._error
        End Using
    End Function

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        _tick.Start()
        Try
            Await Task.Run(_work)
        Catch ex As Exception
            _error = ex
        End Try
        _done = True
        _tick.Stop()
        Close()
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If Not _done Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Using accent As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(accent, 0, 0, ClientSize.Width, UiHelper.Dpi(4))
        End Using
        Dim pad As Integer = UiHelper.Dpi(24)
        TextRenderer.DrawText(g, _message, UiTheme.FontHeading, New Rectangle(pad, UiHelper.Dpi(22), ClientSize.Width - pad * 2, UiTheme.FontHeading.Height + 4),
                              UiTheme.TextPrimary, TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine)
        TextRenderer.DrawText(g, "Please wait…", UiTheme.FontSmall, New Point(pad, UiHelper.Dpi(54)), UiTheme.TextMuted, TextFormatFlags.NoPrefix)
        ' Track and moving bar.
        Dim track As New Rectangle(pad, UiHelper.Dpi(82), ClientSize.Width - pad * 2, UiHelper.Dpi(6))
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using b As New SolidBrush(UiTheme.TrackOnWhite), path = UiHelper.RoundedRect(track, track.Height / 2.0F)
            g.FillPath(b, path)
        End Using
        Dim barW As Integer = track.Width \ 3
        Dim x As Integer = track.Left - barW + CInt((track.Width + barW) * _phase)
        Dim bar As Rectangle = Rectangle.Intersect(track, New Rectangle(x, track.Top, barW, track.Height))
        If bar.Width > 0 Then
            Using b As New SolidBrush(UiTheme.Gold), path = UiHelper.RoundedRect(bar, track.Height / 2.0F)
                g.FillPath(b, path)
            End Using
        End If
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then _tick.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
