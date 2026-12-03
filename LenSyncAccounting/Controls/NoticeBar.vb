Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Inline message box shown inside a card (login errors, "code sent", dev-mode warnings).
''' Rounded soft-colored fill with a colored bar on the left. Its height follows the wrapped text:
''' set Width first, then call ShowMessage; read Height afterwards to lay out what comes below.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class NoticeBar
    Inherits Control

    Private _kind As MessageKind = MessageKind.Info

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or
                 ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or
                 ControlStyles.SupportsTransparentBackColor, True)
        SetStyle(ControlStyles.Selectable, False)
        UpdateStyles()
        Font = UiTheme.FontBody
        Visible = False
    End Sub

    Public ReadOnly Property Kind As MessageKind
        Get
            Return _kind
        End Get
    End Property

    Private ReadOnly Property PadX As Integer
        Get
            Return UiHelper.Dpi(14)
        End Get
    End Property

    Private ReadOnly Property PadY As Integer
        Get
            Return UiHelper.Dpi(10)
        End Get
    End Property

    Private ReadOnly Property BarWidth As Integer
        Get
            Return UiHelper.Dpi(4)
        End Get
    End Property

    Public Sub ShowMessage(kind As MessageKind, message As String)
        _kind = kind
        Text = If(message, "")
        Height = PreferredHeightFor(Width)
        Visible = True
        Invalidate()
    End Sub

    Public Sub HideMessage()
        Visible = False
    End Sub

    ''' <summary>Height needed to show the current text at the given width.</summary>
    Public Function PreferredHeightFor(width As Integer) As Integer
        Dim textWidth As Integer = Math.Max(20, width - PadX * 2 - BarWidth)
        Dim size As Size = TextRenderer.MeasureText(If(Text, ""), Font, New Size(textWidth, 0),
                                                    TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
        Return size.Height + PadY * 2
    End Function

    Protected Overrides Sub OnTextChanged(e As EventArgs)
        MyBase.OnTextChanged(e)
        Invalidate()
    End Sub

    Private Sub GetColors(ByRef fill As Color, ByRef bar As Color, ByRef fore As Color)
        Select Case _kind
            Case MessageKind.Error
                fill = UiTheme.DangerSoft : bar = UiTheme.Danger : fore = UiTheme.Danger
            Case MessageKind.Success
                fill = UiTheme.SuccessSoft : bar = UiTheme.Success : fore = UiTheme.Success
            Case MessageKind.Warning
                fill = UiTheme.LightGold : bar = UiTheme.Gold : fore = UiTheme.DarkGold
            Case Else
                fill = UiTheme.InfoSoft : bar = UiTheme.SecondaryBlue : fore = UiTheme.Navy
        End Select
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias

        Dim fill, bar, fore As Color
        GetColors(fill, bar, fore)

        Dim rect As New RectangleF(0, 0, Width - 1.0F, Height - 1.0F)
        Using path As GraphicsPath = UiHelper.RoundedRect(rect, UiHelper.Dpi(CSng(UiTheme.RadiusInput)))
            Using b As New SolidBrush(fill)
                g.FillPath(b, path)
            End Using
            ' Colored bar along the left edge, clipped to the rounded shape.
            Dim oldClip As Region = g.Clip
            g.SetClip(path)
            Using b As New SolidBrush(bar)
                g.FillRectangle(b, 0, 0, BarWidth, Height)
            End Using
            g.Clip = oldClip
        End Using

        Dim textRect As New Rectangle(BarWidth + PadX, PadY, Width - BarWidth - PadX * 2, Height - PadY * 2)
        TextRenderer.DrawText(g, Text, Font, textRect, fore,
                              TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.Left Or TextFormatFlags.Top)
    End Sub

    Protected Overrides Sub OnParentBackColorChanged(e As EventArgs)
        MyBase.OnParentBackColorChanged(e)
        Invalidate()
    End Sub

End Class
