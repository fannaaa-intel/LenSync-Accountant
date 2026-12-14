''' <summary>
''' Card dialog that asks for one line of text: a note or a reason (Flag duplicate, Resolve duplicate).
''' Use the shared Ask helper; it returns Nothing when the user cancels.
''' </summary>
Public Class frmTextPrompt
    Inherits frmCardDialog

    Private ReadOnly txtValue As RoundedTextBox
    Private ReadOnly _required As Boolean
    Private ReadOnly _fieldCaption As String

    Private Sub New(caption As String, title As String, message As String, fieldCaption As String, placeholder As String,
                    okText As String, required As Boolean, destructive As Boolean)
        ContentWidth96 = 420
        _required = required
        _fieldCaption = fieldCaption
        txtValue = NewInput(placeholder, 255)
        SetHeader(caption, title, message)
        AddField(fieldCaption & If(required, "", " (optional)"), txtValue, 6)
        SetButtons(okText, "Cancel")
        TrackInputs(txtValue)
        If destructive Then btnPrimary.ButtonStyle = RoundedButtonStyle.Danger
    End Sub

    Public ReadOnly Property Value As String
        Get
            Return txtValue.Text.Trim()
        End Get
    End Property

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtValue.Focus()
    End Sub

    Protected Overrides Sub OnPrimaryClick()
        If _required AndAlso Value.Length = 0 Then
            ShowNotice(MessageKind.Error, $"Type the {_fieldCaption.ToLowerInvariant()} first.")
            MarkErrors(txtValue)
            Return
        End If
        DialogResult = DialogResult.OK
        Close()
    End Sub

    ''' <summary>Shows the prompt; returns the trimmed text, or Nothing when cancelled.</summary>
    Public Shared Function Ask(owner As IWin32Window, caption As String, title As String, message As String,
                               fieldCaption As String, placeholder As String, okText As String,
                               Optional required As Boolean = False, Optional destructive As Boolean = False) As String
        Using dlg As New frmTextPrompt(caption, title, message, fieldCaption, placeholder, okText, required, destructive)
            Return If(dlg.ShowDialog(owner) = DialogResult.OK, dlg.Value, Nothing)
        End Using
    End Function

End Class
