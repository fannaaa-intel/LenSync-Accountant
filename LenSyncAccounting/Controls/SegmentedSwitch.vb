Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Row of mutually exclusive options in a white rounded frame (the dashboard's Today / Week / Month / Year).
''' The selected option is a navy pill with white text. Click, or focus it and use Left / Right / Home / End.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code"), DefaultEvent("SelectedIndexChanged")>
Public Class SegmentedSwitch
    Inherits Control

    Private _items As String() = {}
    Private _selected As Integer = -1
    Private _hover As Integer = -1

    Public Event SelectedIndexChanged As EventHandler

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        UpdateStyles()
        Font = UiTheme.FontLabel
        BackColor = UiTheme.White
        Cursor = Cursors.Hand
        TabStop = True
        AccessibleRole = AccessibleRole.PageTabList
    End Sub

    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public Property Items As String()
        Get
            Return _items
        End Get
        Set(value As String())
            _items = If(value, New String() {})
            If _selected >= _items.Length Then _selected = _items.Length - 1
            Invalidate()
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
            AccessibleName = If(value >= 0, _items(value), Nothing)
            Invalidate()
            RaiseEvent SelectedIndexChanged(Me, EventArgs.Empty)
        End Set
    End Property

    ''' <summary>Width that fits every option with comfortable padding.</summary>
    Public Function PreferredWidth() As Integer
        Dim w As Integer = UiHelper.Dpi(8)
        For Each item In _items
            w += TextRenderer.MeasureText(item, Font).Width + UiHelper.Dpi(22)
        Next
        Return w
    End Function

    Private Function SegmentBounds(index As Integer) As Rectangle
        Dim pad As Integer = UiHelper.Dpi(4)
        Dim inner As New Rectangle(pad, pad, Width - pad * 2, Height - pad * 2)
        If _items.Length = 0 Then Return inner
        ' Each option gets room for its text; spare width is shared out evenly.
        Dim widths = _items.Select(Function(t) TextRenderer.MeasureText(t, Font).Width + UiHelper.Dpi(22)).ToArray()
        Dim extra As Integer = Math.Max(0, inner.Width - widths.Sum()) \ _items.Length
        Dim x As Integer = inner.X
        For i As Integer = 0 To index - 1
            x += widths(i) + extra
        Next
        Return New Rectangle(x, inner.Y, widths(index) + extra, inner.Height)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using path = UiHelper.RoundedRect(New RectangleF(0, 0, Width - 1.0F, Height - 1.0F), UiHelper.Dpi(CSng(UiTheme.RadiusInput) + 2))
            Using b As New SolidBrush(UiTheme.White)
                g.FillPath(b, path)
            End Using
            Using p As New Pen(If(Focused AndAlso ShowFocusCues, UiTheme.Navy, UiTheme.CardBorder), 1.0F)
                g.DrawPath(p, path)
            End Using
        End Using

        For i As Integer = 0 To _items.Length - 1
            Dim r As Rectangle = SegmentBounds(i)
            Dim fore As Color = UiTheme.TextMuted
            If i = _selected Then
                Using path = UiHelper.RoundedRect(r, UiHelper.Dpi(CSng(UiTheme.RadiusInput)))
                    Using b As New SolidBrush(UiTheme.Navy)
                        g.FillPath(b, path)
                    End Using
                End Using
                fore = UiTheme.TextOnNavy
            ElseIf i = _hover Then
                Using path = UiHelper.RoundedRect(r, UiHelper.Dpi(CSng(UiTheme.RadiusInput)))
                    Using b As New SolidBrush(UiTheme.PageBackground)
                        g.FillPath(b, path)
                    End Using
                End Using
                fore = UiTheme.TextPrimary
            End If
            TextRenderer.DrawText(g, _items(i), Font, r, fore,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or
                                  TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix)
        Next
    End Sub

    Private Function HitTest(p As Point) As Integer
        For i As Integer = 0 To _items.Length - 1
            If SegmentBounds(i).Contains(p) Then Return i
        Next
        Return -1
    End Function

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim h As Integer = HitTest(e.Location)
        If h <> _hover Then
            _hover = h
            Invalidate()
        End If
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = -1
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If e.Button <> MouseButtons.Left Then Return
        Dim h As Integer = HitTest(e.Location)
        If h >= 0 Then SelectedIndex = h
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Select Case keyData
            Case Keys.Left, Keys.Right, Keys.Home, Keys.End : Return True
        End Select
        Return MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        Select Case e.KeyCode
            Case Keys.Left : SelectedIndex = Math.Max(0, _selected - 1)
            Case Keys.Right : SelectedIndex = Math.Min(_items.Length - 1, _selected + 1)
            Case Keys.Home : SelectedIndex = 0
            Case Keys.End : SelectedIndex = _items.Length - 1
        End Select
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

End Class
