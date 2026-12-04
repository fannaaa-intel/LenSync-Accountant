Imports System.ComponentModel
Imports System.Drawing.Drawing2D
Imports System.Runtime.InteropServices

''' <summary>
''' Rounded input box: a borderless TextBox inside a double-buffered, rounded frame.
''' Border turns navy while focused and red when HasError is set. Supports placeholder text,
''' password mode and the usual TextBox members. Key events of the inner box are raised on the
''' wrapper, so KeyDown handlers (e.g. Enter to submit) can be attached to the wrapper itself.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code"), DefaultEvent("TextChanged"), DefaultProperty("Text")>
Public Class RoundedTextBox
    Inherits Control

    Private Const EM_SETCUEBANNER As Integer = &H1501

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Shared Function SendMessage(hWnd As IntPtr, msg As Integer, wParam As IntPtr, lParam As String) As IntPtr
    End Function

    Private ReadOnly _inner As TextBox
    Private _placeholder As String = ""
    Private _hasError As Boolean
    Private _radius As Integer = UiTheme.RadiusInput
    Private _focused As Boolean
    Private _paintHint As Boolean   ' disabled + empty: OnPaint draws the placeholder, the inner box is hidden

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or
                 ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or
                 ControlStyles.SupportsTransparentBackColor, True)
        ' The wrapper itself never takes focus; Tab goes straight to the inner TextBox.
        SetStyle(ControlStyles.Selectable, False)
        UpdateStyles()

        _inner = New TextBox With {
            .BorderStyle = BorderStyle.None,
            .BackColor = UiTheme.White,
            .ForeColor = UiTheme.TextPrimary,
            .Font = Font
        }
        Controls.Add(_inner)

        AddHandler _inner.TextChanged,
            Sub(s, e)
                UpdateDisabledHint()
                OnTextChanged(EventArgs.Empty)
            End Sub
        AddHandler _inner.KeyDown, Sub(s, e) OnKeyDown(e)
        AddHandler _inner.KeyUp, Sub(s, e) OnKeyUp(e)
        AddHandler _inner.KeyPress, Sub(s, e) OnKeyPress(e)
        AddHandler _inner.GotFocus, Sub(s, e) SetFocusedLook(True)
        AddHandler _inner.LostFocus, Sub(s, e) SetFocusedLook(False)
        AddHandler _inner.HandleCreated, Sub(s, e) ApplyPlaceholder()

        Cursor = Cursors.IBeam
    End Sub

    Protected Overrides ReadOnly Property DefaultSize As Size
        Get
            Return New Size(240, 40)
        End Get
    End Property

#Region "Public members"

    ''' <summary>The wrapped TextBox, for anything not forwarded here (AutoComplete, etc.).</summary>
    <Browsable(False), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)>
    Public ReadOnly Property InnerTextBox As TextBox
        Get
            Return _inner
        End Get
    End Property

    <Browsable(True), EditorBrowsable(EditorBrowsableState.Always),
     DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)>
    Public Overrides Property Text As String
        Get
            If _inner Is Nothing Then Return MyBase.Text
            Return _inner.Text
        End Get
        Set(value As String)
            If _inner Is Nothing Then
                MyBase.Text = value
            Else
                _inner.Text = value
            End If
        End Set
    End Property

    ''' <summary>Grey hint shown while the box is empty.</summary>
    <Category("Appearance"), DefaultValue("")>
    Public Property PlaceholderText As String
        Get
            Return _placeholder
        End Get
        Set(value As String)
            _placeholder = If(value, "")
            ApplyPlaceholder()
            UpdateDisabledHint()
        End Set
    End Property

    <Category("Behavior"), DefaultValue(False)>
    Public Property UseSystemPasswordChar As Boolean
        Get
            Return _inner.UseSystemPasswordChar
        End Get
        Set(value As Boolean)
            _inner.UseSystemPasswordChar = value
        End Set
    End Property

    <Category("Behavior"), DefaultValue(32767)>
    Public Property MaxLength As Integer
        Get
            Return _inner.MaxLength
        End Get
        Set(value As Integer)
            _inner.MaxLength = value
        End Set
    End Property

    <Category("Behavior"), DefaultValue(False)>
    Public Property [ReadOnly] As Boolean
        Get
            Return _inner.ReadOnly
        End Get
        Set(value As Boolean)
            _inner.ReadOnly = value
            _inner.BackColor = FillColor()
            Invalidate()
        End Set
    End Property

    <Category("Appearance"), DefaultValue(HorizontalAlignment.Left)>
    Public Property TextAlign As HorizontalAlignment
        Get
            Return _inner.TextAlign
        End Get
        Set(value As HorizontalAlignment)
            _inner.TextAlign = value
        End Set
    End Property

    ''' <summary>Red border, for validation errors.</summary>
    <Category("Appearance"), DefaultValue(False)>
    Public Property HasError As Boolean
        Get
            Return _hasError
        End Get
        Set(value As Boolean)
            _hasError = value
            Invalidate()
        End Set
    End Property

    ''' <summary>Corner radius in logical pixels (scaled for DPI when drawn).</summary>
    <Category("Appearance"), DefaultValue(UiTheme.RadiusInput)>
    Public Property Radius As Integer
        Get
            Return _radius
        End Get
        Set(value As Integer)
            _radius = Math.Max(0, value)
            Invalidate()
        End Set
    End Property

    Public Sub SelectAll()
        _inner.SelectAll()
    End Sub

    Public Sub Clear()
        _inner.Clear()
    End Sub

    ''' <summary>Puts the caret in the inner TextBox.</summary>
    Public Shadows Function Focus() As Boolean
        Return _inner.Focus()
    End Function

    Public Shadows Sub [Select]()
        _inner.Select()
    End Sub

#End Region

#Region "Layout and painting"

    Private ReadOnly Property HorizontalPadding As Integer
        Get
            Return UiHelper.Dpi(12)
        End Get
    End Property

    Private ReadOnly Property MinimumBoxHeight As Integer
        Get
            Return _inner.PreferredHeight + UiHelper.Dpi(12)
        End Get
    End Property

    Protected Overrides Sub SetBoundsCore(x As Integer, y As Integer, width As Integer, height As Integer, specified As BoundsSpecified)
        If _inner IsNot Nothing Then height = Math.Max(height, MinimumBoxHeight)
        MyBase.SetBoundsCore(x, y, width, height, specified)
    End Sub

    Protected Overrides Sub OnLayout(levent As LayoutEventArgs)
        MyBase.OnLayout(levent)
        If _inner Is Nothing Then Return
        Dim pad As Integer = HorizontalPadding
        _inner.SetBounds(pad, Math.Max(0, (Height - _inner.Height) \ 2), Math.Max(10, Width - pad * 2), _inner.Height)
    End Sub

    Protected Overrides Sub OnFontChanged(e As EventArgs)
        MyBase.OnFontChanged(e)
        If _inner Is Nothing Then Return
        _inner.Font = Font
        If Height < MinimumBoxHeight Then Height = MinimumBoxHeight
        PerformLayout()
        Invalidate()
    End Sub

    Private Function FillColor() As Color
        If Not Enabled OrElse _inner.ReadOnly Then Return UiTheme.PageBackground
        Return UiTheme.White
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias

        Dim borderColor As Color = UiTheme.CardBorder
        Dim bw As Single = 1.0F
        If _hasError Then
            borderColor = UiTheme.Danger
            bw = Math.Max(1.0F, CSng(Math.Round(UiHelper.Dpi(1.5F))))
        ElseIf _focused Then
            borderColor = UiTheme.Navy
            bw = Math.Max(1.0F, CSng(Math.Round(UiHelper.Dpi(1.5F))))
        End If

        Dim inset As Single = Math.Max(0.0F, (bw - 1.0F) / 2.0F)
        Dim rect As New RectangleF(inset, inset, Width - 1.0F - inset * 2, Height - 1.0F - inset * 2)
        If rect.Width <= 0 OrElse rect.Height <= 0 Then Return

        Using path As GraphicsPath = UiHelper.RoundedRect(rect, UiHelper.Dpi(CSng(_radius)))
            Using b As New SolidBrush(FillColor())
                g.FillPath(b, path)
            End Using
            Using p As New Pen(borderColor, bw)
                g.DrawPath(p, path)
            End Using
        End Using

        ' A disabled Edit control doesn't draw its cue banner, so the hint is painted here instead.
        If _paintHint Then
            Dim textRect As New Rectangle(_inner.Left, 0, _inner.Width, Height)
            TextRenderer.DrawText(g, _placeholder, Font, textRect, UiTheme.TextDisabled,
                                  TextFormatFlags.TextBoxControl Or TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or
                                  TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
        End If
    End Sub

#End Region

#Region "Behaviour"

    Private Sub SetFocusedLook(value As Boolean)
        _focused = value
        Invalidate()
    End Sub

    Private Sub ApplyPlaceholder()
        If _inner IsNot Nothing AndAlso _inner.IsHandleCreated Then
            ' wParam 1 = keep showing the hint while focused, until the user types.
            SendMessage(_inner.Handle, EM_SETCUEBANNER, New IntPtr(1), _placeholder)
        End If
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        If Not _inner.Focused Then
            _inner.Focus()
            _inner.SelectionStart = _inner.TextLength
        End If
    End Sub

    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        MyBase.OnEnabledChanged(e)
        _inner.BackColor = FillColor()
        UpdateDisabledHint()
        Invalidate()
    End Sub

    ''' <summary>Disabled and empty: hide the inner box so OnPaint can show the placeholder (see OnPaint).</summary>
    Private Sub UpdateDisabledHint()
        If _inner Is Nothing Then Return
        ' Tracked in a field: Control.Visible reads False while the parent isn't shown yet.
        Dim paintHint As Boolean = Not Enabled AndAlso _inner.TextLength = 0 AndAlso _placeholder.Length > 0
        If paintHint <> _paintHint Then
            _paintHint = paintHint
            _inner.Visible = Not paintHint
            Invalidate()
        End If
    End Sub

    Protected Overrides Sub OnParentBackColorChanged(e As EventArgs)
        MyBase.OnParentBackColorChanged(e)
        Invalidate()
    End Sub

#End Region

End Class
