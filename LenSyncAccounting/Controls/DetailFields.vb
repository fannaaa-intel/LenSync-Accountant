''' <summary>One label / value line (or a section heading) of a details dialog (income, expense records).</summary>
Public NotInheritable Class DetailField
    Public ReadOnly Label As String
    Public ReadOnly Value As String
    Public ReadOnly Color As Color
    Public ReadOnly IsHeading As Boolean
    Public ReadOnly Wrap As Boolean
    ''' <summary>Most lines a wrapped value may take (longer text ends with …).</summary>
    Public Property MaxLines As Integer = 3

    Public Sub New(label As String, value As String, Optional color As Color = Nothing, Optional wrap As Boolean = False,
                   Optional isHeading As Boolean = False)
        Me.Label = label
        Me.Value = If(value, "")
        Me.Color = If(color.IsEmpty, UiTheme.TextPrimary, color)
        Me.Wrap = wrap
        Me.IsHeading = isHeading
    End Sub

    Public Shared Function Heading(text As String) As DetailField
        Return New DetailField(text, "", isHeading:=True)
    End Function
End Class

''' <summary>Details tab: columns of fields, each with gold-underlined section headings.</summary>
Public NotInheritable Class DetailFieldColumns
    Inherits Control

    Private _columns As New List(Of List(Of DetailField))

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw, True)
        SetStyle(ControlStyles.Selectable, False)
    End Sub

    Public Sub SetColumns(columns As List(Of List(Of DetailField)))
        _columns = columns
        AccessibleDescription = String.Join("; ", columns.SelectMany(Function(c) c).Where(Function(f) Not f.IsHeading).
                                            Select(Function(f) f.Label & ": " & f.Value))
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(BackColor)
        If _columns.Count = 0 Then Return
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Const wrapFlags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.WordBreak Or TextFormatFlags.EndEllipsis
        Dim gap As Integer = UiHelper.Dpi(28)
        Dim colW As Integer = (Width - gap * (_columns.Count - 1)) \ _columns.Count
        Dim labelW As Integer = UiHelper.Dpi(104)
        Dim lineH As Integer = UiTheme.FontBody.Height
        For c As Integer = 0 To _columns.Count - 1
            Dim x As Integer = c * (colW + gap)
            Dim y As Integer = 0
            For Each f In _columns(c)
                If f.IsHeading Then
                    If y > 0 Then y += UiHelper.Dpi(12)
                    TextRenderer.DrawText(g, f.Label.ToUpperInvariant(), UiTheme.FontCaption, New Rectangle(x, y, colW, UiTheme.FontCaption.Height),
                                          UiTheme.DarkGold, one)
                    y += UiTheme.FontCaption.Height + UiHelper.Dpi(4)
                    Using p As New Pen(UiTheme.LightGoldBorder, 1.0F)
                        g.DrawLine(p, x, y, x + colW, y)
                    End Using
                    y += UiHelper.Dpi(8)
                    Continue For
                End If
                Dim valueW As Integer = Math.Max(10, colW - labelW)
                Dim h As Integer = lineH
                If f.Wrap Then
                    h = Math.Min(lineH * f.MaxLines + UiHelper.Dpi(4), TextRenderer.MeasureText(g, f.Value, UiTheme.FontBody, New Size(valueW, 0), wrapFlags).Height)
                    h = Math.Max(lineH, h)
                End If
                TextRenderer.DrawText(g, f.Label, UiTheme.FontSmall, New Rectangle(x, y + (lineH - UiTheme.FontSmall.Height) \ 2, labelW - UiHelper.Dpi(8), UiTheme.FontSmall.Height),
                                      UiTheme.TextMuted, one)
                TextRenderer.DrawText(g, f.Value, UiTheme.FontBody, New Rectangle(x + labelW, y, valueW, h), f.Color, If(f.Wrap, wrapFlags, one))
                y += h + UiHelper.Dpi(7)
            Next
        Next
    End Sub

    ''' <summary>The height the columns need at the given width (same rules as OnPaint).</summary>
    Public Function PreferredHeightFor(width As Integer) As Integer
        If _columns.Count = 0 Then Return 0
        Const wrapFlags As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.WordBreak Or TextFormatFlags.EndEllipsis
        Dim gap As Integer = UiHelper.Dpi(28)
        Dim colW As Integer = (width - gap * (_columns.Count - 1)) \ _columns.Count
        Dim valueW As Integer = Math.Max(10, colW - UiHelper.Dpi(104))
        Dim lineH As Integer = UiTheme.FontBody.Height
        Dim best As Integer = 0
        For Each col In _columns
            Dim y As Integer = 0
            For Each f In col
                If f.IsHeading Then
                    If y > 0 Then y += UiHelper.Dpi(12)
                    y += UiTheme.FontCaption.Height + UiHelper.Dpi(12)
                    Continue For
                End If
                Dim h As Integer = lineH
                If f.Wrap Then h = Math.Max(lineH, Math.Min(lineH * f.MaxLines + UiHelper.Dpi(4), TextRenderer.MeasureText(f.Value, UiTheme.FontBody, New Size(valueW, 0), wrapFlags).Height))
                y += h + UiHelper.Dpi(7)
            Next
            best = Math.Max(best, y)
        Next
        Return best
    End Function
End Class
