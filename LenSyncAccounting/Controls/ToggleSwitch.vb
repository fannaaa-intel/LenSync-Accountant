Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' On/off switch: a pill-shaped track with a sliding knob and the caption to its right.
''' Still a CheckBox (Checked, CheckedChanged, Space to toggle, Tab focus), only drawn differently.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class ToggleSwitch
    Inherits CheckBox

    Private Const TrackWidth96 As Integer = 36
    Private Const TrackHeight96 As Integer = 20
    Private Const Gap96 As Integer = 10
    Private Const Margin96 As Integer = 2   ' room for the keyboard focus ring around the track

    Private ReadOnly _anim As New Timer With {.Interval = 15}
    Private _pos As Single          ' knob position: 0 = off, 1 = on (animated)
    Private _from As Single
    Private _animStart As DateTime
    Private _hover As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or
                 ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or
                 ControlStyles.SupportsTransparentBackColor, True)
        UpdateStyles()
        Font = UiTheme.FontSmall
        ForeColor = UiTheme.TextPrimary
        Cursor = Cursors.Hand
        AutoSize = True
        AddHandler _anim.Tick, AddressOf AnimTick
    End Sub

    Public Overrides Function GetPreferredSize(proposedSize As Size) As Size
        Dim textSize As Size = TextRenderer.MeasureText(If(Text, ""), Font, New Size(Integer.MaxValue, Integer.MaxValue),
                                                        TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine)
        Dim m As Integer = UiHelper.Dpi(Margin96)
        Dim w As Integer = m + UiHelper.Dpi(TrackWidth96) + m
        If Not String.IsNullOrEmpty(Text) Then w += UiHelper.Dpi(Gap96) + textSize.Width + UiHelper.Dpi(2)
        Dim h As Integer = Math.Max(UiHelper.Dpi(TrackHeight96) + m * 2, textSize.Height + UiHelper.Dpi(4))
        Return New Size(w, h)
    End Function

    Protected Overrides Sub OnCheckedChanged(e As EventArgs)
        MyBase.OnCheckedChanged(e)
        Dim target As Single = If(Checked, 1.0F, 0.0F)
        If Not IsHandleCreated OrElse Not Visible Then
            _pos = target
            Invalidate()
            Return
        End If
        _from = _pos
        _animStart = DateTime.Now
        _anim.Start()
    End Sub

    Private Sub AnimTick(sender As Object, e As EventArgs)
        Dim t As Double = Math.Min(1.0, (DateTime.Now - _animStart).TotalMilliseconds / 160.0)
        Dim eased As Single = CSng(1 - Math.Pow(1 - t, 3))
        Dim target As Single = If(Checked, 1.0F, 0.0F)
        _pos = _from + (target - _from) * eased
        If t >= 1 Then
            _pos = target
            _anim.Stop()
        End If
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(pevent As PaintEventArgs)
        Dim g As Graphics = pevent.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias

        Dim m As Single = UiHelper.Dpi(CSng(Margin96))
        Dim tw As Single = UiHelper.Dpi(CSng(TrackWidth96))
        Dim th As Single = UiHelper.Dpi(CSng(TrackHeight96))
        Dim track As New RectangleF(m, (Height - th) / 2.0F, tw, th)

        Dim offColor As Color = If(_hover, UiHelper.Blend(UiTheme.ToggleOff, UiTheme.TextMuted, 0.25F), UiTheme.ToggleOff)
        Dim onColor As Color = If(_hover, UiHelper.Blend(UiTheme.Navy, UiTheme.White, 0.12F), UiTheme.Navy)
        Dim fill As Color = UiHelper.Blend(offColor, onColor, _pos)
        If Not Enabled Then fill = UiHelper.Blend(fill, UiTheme.PageBackground, 0.55F)

        If Focused AndAlso ShowFocusCues Then
            Dim ring As RectangleF = RectangleF.Inflate(track, m, m)
            Using path As GraphicsPath = UiHelper.RoundedRect(ring, ring.Height / 2.0F)
                Using b As New SolidBrush(UiTheme.FocusHalo)
                    g.FillPath(b, path)
                End Using
            End Using
        End If

        Using path As GraphicsPath = UiHelper.RoundedRect(track, th / 2.0F)
            Using b As New SolidBrush(fill)
                g.FillPath(b, path)
            End Using
        End Using

        Dim inset As Single = UiHelper.Dpi(3.0F)
        Dim d As Single = th - inset * 2
        Dim kx As Single = track.X + inset + (tw - d - inset * 2) * _pos
        Dim ky As Single = track.Y + inset
        Using shadow As New SolidBrush(Color.FromArgb(40, UiTheme.Navy))
            g.FillEllipse(shadow, kx, ky + UiHelper.Dpi(1.0F), d, d)
        End Using
        Using knob As New SolidBrush(UiTheme.White)
            g.FillEllipse(knob, kx, ky, d, d)
        End Using

        If Not String.IsNullOrEmpty(Text) Then
            Dim textLeft As Integer = CInt(track.Right + UiHelper.Dpi(Gap96))
            Dim textRect As New Rectangle(textLeft, 0, Math.Max(0, Width - textLeft), Height)
            Dim flags As TextFormatFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or
                                           TextFormatFlags.SingleLine Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis
            If Not ShowKeyboardCues Then flags = flags Or TextFormatFlags.HidePrefix
            TextRenderer.DrawText(g, Text, Font, textRect, If(Enabled, ForeColor, UiTheme.TextDisabled), flags)
        End If
    End Sub

    Protected Overrides Sub OnMouseEnter(eventargs As EventArgs)
        MyBase.OnMouseEnter(eventargs)
        _hover = True
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(eventargs As EventArgs)
        MyBase.OnMouseLeave(eventargs)
        _hover = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        MyBase.OnEnabledChanged(e)
        _hover = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnParentBackColorChanged(e As EventArgs)
        MyBase.OnParentBackColorChanged(e)
        Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then _anim.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
