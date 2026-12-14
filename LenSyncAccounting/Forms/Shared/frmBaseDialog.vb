''' <summary>
''' Base for every POP-UP dialog (Add Operating Expense, details, user editor, confirmations):
''' normal size, FixedDialog border, centered on the window that opened it, white background.
''' Open with  dlg.ShowDialog(Me)  so it centers on its owner.
'''
''' Cancel confirmation (the only place it is asked): an input dialog names its fields once with TrackInputs and calls
''' MarkClean after it fills them from the database. Closing with Cancel, Esc or X while IsDirty asks "Are you sure
''' you want to cancel?". Saving (DialogResult.OK) and dialogs that track nothing never ask.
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

#Region "Cancel confirmation"

    Private ReadOnly _clean As New Dictionary(Of Control, String)
    Private _cleanExtra As String = ""
    Private _closeWithoutAsking As Boolean

    ''' <summary>Names the dialog's input fields; their current values count as "nothing changed".</summary>
    Protected Sub TrackInputs(ParamArray inputs As Control())
        For Each c In inputs
            _clean(c) = InputValue(c)
        Next
        _cleanExtra = ExtraInput()
    End Sub

    ''' <summary>The values shown now are the starting point (call it after loading a record or the defaults).</summary>
    Protected Sub MarkClean()
        TrackInputs(_clean.Keys.ToArray())
    End Sub

    ''' <summary>Input that isn't simply a field's value (a picked file, a number shown in two ways).</summary>
    Protected Overridable Function ExtraInput() As String
        Return ""
    End Function

    ''' <summary>True when something was typed or changed since the dialog opened or loaded.</summary>
    Public ReadOnly Property IsDirty As Boolean
        Get
            Return _clean.Any(Function(f) InputValue(f.Key) <> f.Value) OrElse ExtraInput() <> _cleanExtra
        End Get
    End Property

    Private Shared Function InputValue(c As Control) As String
        Dim inv As Globalization.CultureInfo = Globalization.CultureInfo.InvariantCulture
        If TypeOf c Is RoundedDropDown Then Return DirectCast(c, RoundedDropDown).SelectedIndex.ToString(inv)
        If TypeOf c Is SegmentedSwitch Then Return DirectCast(c, SegmentedSwitch).SelectedIndex.ToString(inv)
        If TypeOf c Is CheckBox Then Return DirectCast(c, CheckBox).Checked.ToString(inv)
        If TypeOf c Is RoundedDatePicker Then
            Dim d As RoundedDatePicker = DirectCast(c, RoundedDatePicker)
            Return If(d.IsEmpty, "", d.Value.ToString("yyyy-MM-dd", inv))
        End If
        If TypeOf c Is RoundedTextBox Then Return c.Text.Trim()
        Throw New ArgumentException("Not an input field: " & c.GetType().Name)
    End Function

    ''' <summary>Closes the dialog without the question (the session was ended by an administrator).</summary>
    Public Sub CloseWithoutAsking()
        _closeWithoutAsking = True
        Close()
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        ' Windows shutting down or the program ending isn't a Cancel.
        Dim byUser As Boolean = e.CloseReason = CloseReason.None OrElse e.CloseReason = CloseReason.UserClosing
        If e.Cancel OrElse _closeWithoutAsking OrElse DialogResult <> DialogResult.Cancel OrElse Not byUser OrElse Not IsDirty Then Return
        Dim yes As Boolean = frmMessage.Confirm(Me, "Cancel", "Are you sure you want to cancel?", "Yes", "No")
        ' The session may have been ended while the question was open: then it closes whatever the answer.
        e.Cancel = Not yes AndAlso Not _closeWithoutAsking
    End Sub

#End Region

End Class
