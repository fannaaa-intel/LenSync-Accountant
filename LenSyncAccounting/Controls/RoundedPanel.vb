Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Card / tile container with rounded corners and an optional border. Double-buffered.
''' BackColor is the card's fill, so child controls inherit it; the corners outside the curve
''' are painted with the parent's color so the edge looks smooth on any background.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class RoundedPanel
    Inherits Panel

    Private _radius As Integer = UiTheme.RadiusTile
    Private _borderColor As Color = UiTheme.CardBorder
    Private _borderWidth As Integer = 1

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or
                 ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw, True)
        UpdateStyles()
        BackColor = UiTheme.White
        Padding = New Padding(16)
    End Sub

    ''' <summary>Corner radius in logical pixels (scaled for DPI when drawn).</summary>
    <Category("Appearance"), DefaultValue(UiTheme.RadiusTile)>
    Public Property Radius As Integer
        Get
            Return _radius
        End Get
        Set(value As Integer)
            _radius = Math.Max(0, value)
            Invalidate()
        End Set
    End Property

    <Category("Appearance")>
    Public Property BorderColor As Color
        Get
            Return _borderColor
        End Get
        Set(value As Color)
            _borderColor = value
            Invalidate()
        End Set
    End Property

    Private Function ShouldSerializeBorderColor() As Boolean
        Return _borderColor <> UiTheme.CardBorder
    End Function

    Private Sub ResetBorderColor()
        BorderColor = UiTheme.CardBorder
    End Sub

    ''' <summary>Border thickness in logical pixels; 0 = no border.</summary>
    <Category("Appearance"), DefaultValue(1)>
    Public Property BorderWidth As Integer
        Get
            Return _borderWidth
        End Get
        Set(value As Integer)
            _borderWidth = Math.Max(0, value)
            Invalidate()
        End Set
    End Property

    Protected Overrides Sub OnPaintBackground(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias

        ' A pen of width w is centered on the path; inset by (w-1)/2 so the border sits on the
        ' outermost pixels of the control.
        Dim bw As Single = If(_borderWidth > 0, Math.Max(1.0F, CSng(Math.Round(UiHelper.Dpi(CSng(_borderWidth))))), 0.0F)
        Dim inset As Single = Math.Max(0.0F, (bw - 1.0F) / 2.0F)
        Dim rect As New RectangleF(inset, inset, Width - 1.0F - inset * 2, Height - 1.0F - inset * 2)
        If rect.Width <= 0 OrElse rect.Height <= 0 Then Return

        Using path As GraphicsPath = UiHelper.RoundedRect(rect, UiHelper.Dpi(CSng(_radius)))
            Using fill As New SolidBrush(BackColor)
                g.FillPath(fill, path)
            End Using
            If bw > 0 Then
                Using pen As New Pen(_borderColor, bw)
                    g.DrawPath(pen, path)
                End Using
            End If
        End Using
    End Sub

    Protected Overrides Sub OnParentBackColorChanged(e As EventArgs)
        MyBase.OnParentBackColorChanged(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnParentChanged(e As EventArgs)
        MyBase.OnParentChanged(e)
        Invalidate()
    End Sub

End Class
