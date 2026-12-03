Imports System.Drawing.Drawing2D
Imports System.Reflection

''' <summary>
''' Small drawing and layout helpers shared by the custom controls and forms.
''' </summary>
Public NotInheritable Class UiHelper

    Private Sub New()
    End Sub

    Private Shared _dpiScale As Single = 0

    ''' <summary>
    ''' Screen scale factor (1.0 at 100%, 1.5 at 150%). The app is system-DPI aware,
    ''' so this is fixed for the whole session.
    ''' </summary>
    Public Shared ReadOnly Property DpiScale As Single
        Get
            If _dpiScale <= 0 Then
                Using g As Graphics = Graphics.FromHwnd(IntPtr.Zero)
                    _dpiScale = g.DpiX / 96.0F
                End Using
            End If
            Return _dpiScale
        End Get
    End Property

    ''' <summary>
    ''' Converts a size in logical (100%) pixels to real pixels. Use it for any size set in code;
    ''' sizes set in the designer are scaled by AutoScaleMode.Dpi already.
    ''' </summary>
    Public Shared Function Dpi(logicalPixels As Integer) As Integer
        Return CInt(Math.Round(logicalPixels * DpiScale))
    End Function

    Public Shared Function Dpi(logicalPixels As Single) As Single
        Return logicalPixels * DpiScale
    End Function

    ''' <summary>
    ''' A rounded rectangle path. Radius is in real pixels and is clamped to fit the rectangle.
    ''' </summary>
    Public Shared Function RoundedRect(bounds As RectangleF, radius As Single) As GraphicsPath
        Dim path As New GraphicsPath()
        Dim r As Single = Math.Max(0.0F, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2.0F))
        If r < 0.5F Then
            path.AddRectangle(bounds)
            Return path
        End If
        Dim d As Single = r * 2.0F
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90)
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90)
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90)
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90)
        path.CloseFigure()
        Return path
    End Function

    ''' <summary>
    ''' The first non-transparent BackColor walking up from the control. Used to paint the corners
    ''' outside a rounded shape so they blend into whatever is behind it.
    ''' </summary>
    Public Shared Function EffectiveBackColor(control As Control) As Color
        Dim c As Control = control
        While c IsNot Nothing
            If c.BackColor.A = 255 Then Return c.BackColor
            c = c.Parent
        End While
        Return UiTheme.PageBackground
    End Function

    ''' <summary>Mixes two colors; amount 0 = first color, 1 = second color.</summary>
    Public Shared Function Blend(baseColor As Color, mixColor As Color, amount As Single) As Color
        Dim a As Single = Math.Max(0.0F, Math.Min(1.0F, amount))
        Return Color.FromArgb(
            CInt(baseColor.R + (CInt(mixColor.R) - baseColor.R) * a),
            CInt(baseColor.G + (CInt(mixColor.G) - baseColor.G) * a),
            CInt(baseColor.B + (CInt(mixColor.B) - baseColor.B) * a))
    End Function

    ''' <summary>
    ''' Turns on double buffering for controls that don't expose it publicly
    ''' (Panel, TableLayoutPanel, FlowLayoutPanel, DataGridView...) to stop flicker on resize.
    ''' </summary>
    Public Shared Sub SetDoubleBuffered(control As Control, Optional includeChildren As Boolean = False)
        If control Is Nothing Then Return
        Dim prop As PropertyInfo = GetType(Control).GetProperty("DoubleBuffered", BindingFlags.Instance Or BindingFlags.NonPublic)
        prop?.SetValue(control, True, Nothing)
        If includeChildren Then
            For Each child As Control In control.Controls
                SetDoubleBuffered(child, True)
            Next
        End If
    End Sub

    ''' <summary>
    ''' Width of one line of text as TextRenderer draws it with NoPadding. Measure WITHOUT EndEllipsis:
    ''' with it (and no width limit) MeasureText comes back too narrow and the text gets cut off.
    ''' </summary>
    Public Shared Function TextWidth(g As Graphics, text As String, font As Font) As Integer
        If String.IsNullOrEmpty(text) Then Return 0
        Return TextRenderer.MeasureText(g, text, font, New Size(Integer.MaxValue, Integer.MaxValue),
                                        TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine).Width
    End Function

    ''' <summary>Width of text drawn with extra space between letters (see DrawSpaced).</summary>
    Public Shared Function MeasureSpaced(g As Graphics, text As String, font As Font, tracking As Single) As Single
        If String.IsNullOrEmpty(text) Then Return 0
        Dim total As Single = 0
        Const flags As TextFormatFlags = TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix
        For Each ch As Char In text
            total += TextRenderer.MeasureText(g, ch.ToString(), font, New Size(Integer.MaxValue, Integer.MaxValue), flags).Width
        Next
        Return total + tracking * (text.Length - 1)
    End Function

    ''' <summary>
    ''' Draws text letter by letter with extra spacing (tracking, in real pixels), like the small caps
    ''' captions "LOG IN" and the LENSYNC wordmark. x is the left edge, or the center when centered = True.
    ''' </summary>
    Public Shared Sub DrawSpaced(g As Graphics, text As String, font As Font, color As Color,
                                 x As Single, y As Single, tracking As Single, Optional centered As Boolean = False)
        If String.IsNullOrEmpty(text) Then Return
        Const flags As TextFormatFlags = TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix
        Dim cursor As Single = If(centered, x - MeasureSpaced(g, text, font, tracking) / 2.0F, x)
        For Each ch As Char In text
            Dim s As String = ch.ToString()
            TextRenderer.DrawText(g, s, font, New Point(CInt(Math.Round(cursor)), CInt(Math.Round(y))), color, flags)
            cursor += TextRenderer.MeasureText(g, s, font, New Size(Integer.MaxValue, Integer.MaxValue), flags).Width + tracking
        Next
    End Sub

    ''' <summary>Puts a child control in the middle of its parent's client area.</summary>
    Public Shared Sub CenterInParent(child As Control)
        If child Is Nothing OrElse child.Parent Is Nothing Then Return
        Dim area As Rectangle = child.Parent.DisplayRectangle
        child.Location = New Point(
            area.X + Math.Max(0, (area.Width - child.Width) \ 2),
            area.Y + Math.Max(0, (area.Height - child.Height) \ 2))
    End Sub

End Class
