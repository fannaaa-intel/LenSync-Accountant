''' <summary>
''' Base for every MAIN window (login, main shell): opens maximized, page background,
''' Segoe UI, double-buffered, DPI-scaled. Lay children out with Dock / Anchor / TableLayoutPanel
''' so they resize cleanly from 1366×768 up to 1920×1080.
''' </summary>
Public Class frmBaseWindow
    Inherits Form

    Public Sub New()
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = UiTheme.FontBody
        BackColor = UiTheme.PageBackground
        ForeColor = UiTheme.TextPrimary
        Text = AppInfo.ProductTitle
        Icon = AppInfo.AppIcon
        StartPosition = FormStartPosition.CenterScreen
        ' Restored (un-maximized) size and the smallest size the user can drag it to.
        ClientSize = New Size(1280, 760)
        MinimumSize = New Size(960, 600)
        WindowState = FormWindowState.Maximized
        DoubleBuffered = True
        ResumeLayout(False)
    End Sub

End Class
