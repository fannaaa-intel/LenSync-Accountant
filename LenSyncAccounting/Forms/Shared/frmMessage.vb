''' <summary>Kind of message; sets the accent color of the dialog.</summary>
Public Enum MessageKind
    Info
    Success
    Warning
    [Error]
End Enum

''' <summary>
''' Themed replacement for MessageBox: white card, colored accent line, rounded buttons.
''' Use the shared helpers: frmMessage.ShowInfo / ShowSuccess / ShowWarning / ShowError / Confirm.
''' </summary>
Public Class frmMessage

    Private _kind As MessageKind = MessageKind.Info

    Public Sub New()
        InitializeComponent()
        ApplyTheme()
    End Sub

    Private Sub ApplyTheme()
        lblTitle.Font = UiTheme.FontHeading
        lblTitle.ForeColor = UiTheme.TextPrimary
        lblMessage.Font = UiTheme.FontBody
        lblMessage.ForeColor = UiTheme.TextMuted
        Select Case _kind
            Case MessageKind.Success : pnlAccent.BackColor = UiTheme.Success
            Case MessageKind.Error : pnlAccent.BackColor = UiTheme.Danger
            Case Else : pnlAccent.BackColor = UiTheme.Gold
        End Select
    End Sub

    Private Sub Setup(kind As MessageKind, title As String, message As String,
                      okText As String, cancelText As String, destructive As Boolean)
        _kind = kind
        lblTitle.Text = title
        lblMessage.Text = message
        btnOk.Text = okText
        btnOk.ButtonStyle = If(destructive, RoundedButtonStyle.Danger, RoundedButtonStyle.Primary)

        If String.IsNullOrEmpty(cancelText) Then
            ' Single-button message: Esc and Enter both close it.
            btnCancel.Visible = False
            CancelButton = btnOk
        Else
            btnCancel.Text = cancelText
            btnCancel.Visible = True
            CancelButton = btnCancel
        End If
        ApplyTheme()
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        ' Safer default for confirmations: focus Cancel so Enter doesn't delete by accident.
        If btnCancel.Visible AndAlso btnOk.ButtonStyle = RoundedButtonStyle.Danger Then
            btnCancel.Focus()
        Else
            btnOk.Focus()
        End If
    End Sub

    Private Shared Function Run(owner As IWin32Window, kind As MessageKind, title As String, message As String,
                                okText As String, cancelText As String, destructive As Boolean) As DialogResult
        Using dlg As New frmMessage()
            dlg.Setup(kind, title, message, okText, cancelText, destructive)
            If owner Is Nothing Then
                dlg.StartPosition = FormStartPosition.CenterScreen
                Return dlg.ShowDialog()
            End If
            Return dlg.ShowDialog(owner)
        End Using
    End Function

    Public Shared Sub ShowInfo(owner As IWin32Window, title As String, message As String)
        Run(owner, MessageKind.Info, title, message, "OK", Nothing, False)
    End Sub

    Public Shared Sub ShowSuccess(owner As IWin32Window, title As String, message As String)
        Run(owner, MessageKind.Success, title, message, "OK", Nothing, False)
    End Sub

    Public Shared Sub ShowWarning(owner As IWin32Window, title As String, message As String)
        Run(owner, MessageKind.Warning, title, message, "OK", Nothing, False)
    End Sub

    Public Shared Sub ShowError(owner As IWin32Window, title As String, message As String)
        Run(owner, MessageKind.Error, title, message, "OK", Nothing, False)
    End Sub

    ''' <summary>
    ''' Three choices, right to left: okText (OK, primary), middleText (Yes), cancelText (Cancel; Esc too).
    ''' Used after an export: Open file / Open folder / Close.
    ''' </summary>
    Public Shared Function Choose(owner As IWin32Window, kind As MessageKind, title As String, message As String,
                                  okText As String, middleText As String, cancelText As String) As DialogResult
        Using dlg As New frmMessage()
            dlg.Setup(kind, title, message, okText, cancelText, False)
            Dim middle As New RoundedButton() With {
                .Name = "btnMiddle", .Text = middleText, .ButtonStyle = RoundedButtonStyle.Secondary,
                .DialogResult = DialogResult.Yes, .Size = dlg.btnCancel.Size, .Margin = dlg.btnCancel.Margin}
            Dim width As Integer = TextRenderer.MeasureText(middleText, middle.Font).Width + UiHelper.Dpi(32)
            middle.Width = Math.Max(middle.Width, width)
            For Each b In New RoundedButton() {dlg.btnOk, dlg.btnCancel}
                b.Width = Math.Max(b.Width, TextRenderer.MeasureText(b.Text, b.Font).Width + UiHelper.Dpi(32))
            Next
            dlg.flpButtons.Controls.Add(middle)
            dlg.flpButtons.Controls.SetChildIndex(middle, 1)   ' OK | Open folder | Close, right to left
            dlg.btnCancel.TabIndex = 2
            middle.TabIndex = 1
            If owner Is Nothing Then dlg.StartPosition = FormStartPosition.CenterScreen
            Return If(owner Is Nothing, dlg.ShowDialog(), dlg.ShowDialog(owner))
        End Using
    End Function

    ''' <summary>Yes/No style question. Returns True when the user clicks the OK button.</summary>
    Public Shared Function Confirm(owner As IWin32Window, title As String, message As String,
                                   Optional okText As String = "Yes",
                                   Optional cancelText As String = "Cancel",
                                   Optional destructive As Boolean = False) As Boolean
        Dim kind As MessageKind = If(destructive, MessageKind.Error, MessageKind.Warning)
        Return Run(owner, kind, title, message, okText, cancelText, destructive) = DialogResult.OK
    End Function

End Class
