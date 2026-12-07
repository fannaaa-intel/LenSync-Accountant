Imports System.ComponentModel

''' <summary>
''' Themed drop-down list (the filters' Service / Method / Review / date preset): a RoundedField that opens
''' a menu of its items, the selected one ticked. SelectedIndexChanged fires for user and code changes alike.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code"), DefaultEvent("SelectedIndexChanged")>
Public Class RoundedDropDown
    Inherits RoundedField

    Private _items As String() = {}
    Private _selected As Integer = -1
    Private ReadOnly _menu As New ContextMenuStrip()

    Public Event SelectedIndexChanged As EventHandler

    Public Sub New()
        _menu.ShowImageMargin = False
        _menu.ShowCheckMargin = True
        _menu.Font = UiTheme.FontBody
        _menu.Renderer = New ToolStripProfessionalRenderer(New MenuColors()) With {.RoundedEdges = False}
        AddHandler _menu.Closed, Sub(s, e) SetDropped(False)
    End Sub

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Items As String()
        Get
            Return _items
        End Get
        Set(value As String())
            _items = If(value, New String() {})
            If _selected >= _items.Length Then _selected = _items.Length - 1
            RefreshText()
        End Set
    End Property

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property SelectedIndex As Integer
        Get
            Return _selected
        End Get
        Set(value As Integer)
            value = Math.Max(-1, Math.Min(_items.Length - 1, value))
            If value = _selected Then Return
            _selected = value
            RefreshText()
            RaiseEvent SelectedIndexChanged(Me, EventArgs.Empty)
        End Set
    End Property

    ''' <summary>The selected text ("" when nothing is selected).</summary>
    Public ReadOnly Property SelectedItem As String
        Get
            Return If(_selected >= 0, _items(_selected), "")
        End Get
    End Property

    Private _note As String = ""
    Private _highlightActive As Boolean

    ''' <summary>Muted text after the selected item (e.g. the date range after "This month").</summary>
    <Category("Appearance"), DefaultValue("")>
    Public Property Note As String
        Get
            Return _note
        End Get
        Set(value As String)
            _note = If(value, "")
            Invalidate()
        End Set
    End Property

    ''' <summary>Draw the value in semibold navy while an item other than the first ("All ...") is selected.</summary>
    <Category("Appearance"), DefaultValue(False)>
    Public Property HighlightActive As Boolean
        Get
            Return _highlightActive
        End Get
        Set(value As Boolean)
            _highlightActive = value
            Invalidate()
        End Set
    End Property

    Protected Overrides Function DisplayText() As String
        Return SelectedItem
    End Function

    Protected Overrides Function DisplayNote() As String
        Return _note
    End Function

    Protected Overrides Function IsActive() As Boolean
        Return _highlightActive AndAlso _selected > 0
    End Function

    Protected Overrides ReadOnly Property Glyph As String
        Get
            Return Icons.ChevronDown
        End Get
    End Property

    Protected Overrides Sub StepValue(delta As Integer)
        If _items.Length = 0 Then Return
        SelectedIndex = Math.Max(0, Math.Min(_items.Length - 1, _selected + delta))
    End Sub

    Protected Overrides Sub OpenPopup()
        If _items.Length = 0 Then Return
        _menu.Items.Clear()
        For i As Integer = 0 To _items.Length - 1
            Dim index As Integer = i
            Dim item As New ToolStripMenuItem(_items(i)) With {
                .Checked = i = _selected, .Padding = New Padding(0, UiHelper.Dpi(3), 0, UiHelper.Dpi(3))}
            AddHandler item.Click, Sub(s, e) SelectedIndex = index
            _menu.Items.Add(item)
        Next
        _menu.MinimumSize = New Size(Width, 0)
        SetDropped(True)
        _menu.Show(Me, New Point(0, Height + UiHelper.Dpi(2)))
        Dim current = _menu.Items.OfType(Of ToolStripMenuItem)().FirstOrDefault(Function(m) m.Checked)
        current?.Select()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then _menu.Dispose()
        MyBase.Dispose(disposing)
    End Sub

    ''' <summary>Menu colors from the theme: white menu, light-blue highlight, card-border edge.</summary>
    Friend NotInheritable Class MenuColors
        Inherits ProfessionalColorTable

        Public Overrides ReadOnly Property ToolStripDropDownBackground As Color
            Get
                Return UiTheme.White
            End Get
        End Property

        Public Overrides ReadOnly Property MenuBorder As Color
            Get
                Return UiTheme.CardBorder
            End Get
        End Property

        Public Overrides ReadOnly Property MenuItemBorder As Color
            Get
                Return UiTheme.GridSelection
            End Get
        End Property

        Public Overrides ReadOnly Property MenuItemSelected As Color
            Get
                Return UiTheme.GridSelection
            End Get
        End Property

        Public Overrides ReadOnly Property CheckBackground As Color
            Get
                Return UiTheme.LightGold
            End Get
        End Property

        Public Overrides ReadOnly Property CheckSelectedBackground As Color
            Get
                Return UiTheme.LightGold
            End Get
        End Property

        Public Overrides ReadOnly Property CheckPressedBackground As Color
            Get
                Return UiTheme.LightGold
            End Get
        End Property

        Public Overrides ReadOnly Property ImageMarginGradientBegin As Color
            Get
                Return UiTheme.White
            End Get
        End Property

        Public Overrides ReadOnly Property ImageMarginGradientMiddle As Color
            Get
                Return UiTheme.White
            End Get
        End Property

        Public Overrides ReadOnly Property ImageMarginGradientEnd As Color
            Get
                Return UiTheme.White
            End Get
        End Property
    End Class

End Class
