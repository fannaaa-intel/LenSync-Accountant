Imports System.ComponentModel

''' <summary>
''' Themed date box: a RoundedField showing "Dec 4, 2026" (or EmptyText when there is no date) that opens a
''' month calendar. SetDate changes it from code without an event; ValuePicked fires only when the user
''' picks a date (calendar, Up / Down), so the screen can switch its date preset to Custom.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code"), DefaultEvent("ValuePicked")>
Public Class RoundedDatePicker
    Inherits RoundedField

    Private _value As Date = Date.Today
    Private _empty As Boolean
    Private _emptyText As String = "Any date"
    Private _allowEmpty As Boolean
    Private ReadOnly _calendar As New MonthCalendar()
    Private ReadOnly _drop As New ToolStripDropDown()

    ''' <summary>The user picked a date.</summary>
    Public Event ValuePicked As EventHandler

    Public Sub New()
        _calendar.MaxSelectionCount = 1
        _calendar.ShowTodayCircle = True
        _calendar.Font = UiTheme.FontBody
        AddHandler _calendar.DateSelected,
            Sub(s, e)
                _drop.Close()
                Pick(e.Start.Date)
            End Sub
        Dim host As New ToolStripControlHost(_calendar) With {.Margin = Padding.Empty, .Padding = Padding.Empty, .AutoSize = True}
        _drop.Items.Add(host)
        _drop.Padding = New Padding(UiHelper.Dpi(4))
        _drop.BackColor = UiTheme.White
        _drop.Renderer = New ToolStripProfessionalRenderer(New RoundedDropDown.MenuColors()) With {.RoundedEdges = False}
        AddHandler _drop.Closed, Sub(s, e) SetDropped(False)
    End Sub

    ''' <summary>The date shown (meaningless while IsEmpty).</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public ReadOnly Property Value As Date
        Get
            Return _value
        End Get
    End Property

    ''' <summary>True when the box shows EmptyText instead of a date (e.g. "All dates").</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public ReadOnly Property IsEmpty As Boolean
        Get
            Return _empty
        End Get
    End Property

    <Category("Appearance"), DefaultValue("Any date")>
    Public Property EmptyText As String
        Get
            Return _emptyText
        End Get
        Set(value As String)
            _emptyText = If(value, "")
            RefreshText()
        End Set
    End Property

    ''' <summary>
    ''' The user may clear the date (optional dates such as a due date): while it has a date, the glyph is an
    ''' X that clears it, and Delete / Backspace clear it too. Clearing raises ValuePicked.
    ''' </summary>
    <Category("Behavior"), DefaultValue(False)>
    Public Property AllowEmpty As Boolean
        Get
            Return _allowEmpty
        End Get
        Set(value As Boolean)
            _allowEmpty = value
            Invalidate()
        End Set
    End Property

    ''' <summary>Sets the date from code (no event). empty = show EmptyText.</summary>
    Public Sub SetDate(value As Date, Optional empty As Boolean = False)
        _value = value.Date
        _empty = empty
        RefreshText()
    End Sub

    Private Sub Pick(d As Date)
        _value = d.Date
        _empty = False
        RefreshText()
        RaiseEvent ValuePicked(Me, EventArgs.Empty)
    End Sub

    Protected Overrides Function DisplayText() As String
        Return If(_empty, _emptyText, _value.ToString("MMM d, yyyy", Formatters.Culture))
    End Function

    Protected Overrides Function IsPlaceholder() As Boolean
        Return _empty
    End Function

    Protected Overrides ReadOnly Property Glyph As String
        Get
            Return If(_allowEmpty AndAlso Not _empty, Icons.Clear, Icons.Calendar)
        End Get
    End Property

    Private Sub ClearValue()
        If _empty Then Return
        _empty = True
        RefreshText()
        RaiseEvent ValuePicked(Me, EventArgs.Empty)
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        ' The X on the right clears an optional date instead of opening the calendar.
        If _allowEmpty AndAlso Not _empty AndAlso Enabled AndAlso e.Button = MouseButtons.Left AndAlso
           e.X >= Width - UiHelper.Dpi(36) Then
            Focus()
            ClearValue()
            Return
        End If
        MyBase.OnMouseDown(e)
    End Sub

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        If _allowEmpty AndAlso (e.KeyCode = Keys.Delete OrElse e.KeyCode = Keys.Back) Then
            e.Handled = True
            ClearValue()
            Return
        End If
        MyBase.OnKeyDown(e)
    End Sub

    Protected Overrides Sub StepValue(delta As Integer)
        Pick(If(_empty, Date.Today, _value.AddDays(delta)))
    End Sub

    Protected Overrides Sub OpenPopup()
        Dim d As Date = If(_empty, Date.Today, _value)
        _calendar.SetDate(d)
        SetDropped(True)
        _drop.Show(Me, New Point(0, Height + UiHelper.Dpi(2)))
        _calendar.Focus()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            _drop.Dispose()
            _calendar.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

End Class
