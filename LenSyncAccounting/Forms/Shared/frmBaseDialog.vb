''' <summary>
''' Base for every POP-UP dialog (Add Operating Expense, details, user editor, confirmations):
''' normal size, FixedDialog border, centered on the window that opened it, white background.
''' Open with  dlg.ShowDialog(Me)  so it centers on its owner.
''' </summary>
Public Class frmBaseDialog
    Inherits Form

    Public Sub New()
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = UiTheme.FontBody
        BackColor = UiTheme.White
        ForeColor = UiTheme.TextPrimary
        Text = AppInfo.ProductName
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False
        MinimizeBox = False
        ShowIcon = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        DoubleBuffered = True
        ResumeLayout(False)
    End Sub

End Class
