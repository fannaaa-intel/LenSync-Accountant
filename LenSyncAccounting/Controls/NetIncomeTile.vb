Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' The big navy Net Income tile of the Bento dashboard: gold caption, large white amount, % change
''' against the previous period, a gold area sparkline, Revenue / Expenses / Profit margin and a gold
''' margin progress bar. Everything is painted, so it scales with the tile.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class NetIncomeTile
    Inherits RoundedPanel

    Private _caption As String = "NET INCOME"
    Private _data As DashboardData

    Public Sub New()
        BackColor = UiTheme.Navy
        BorderWidth = 0
        Radius = 20
    End Sub

    ''' <summary>Nothing = still loading (dashes are shown).</summary>
    Public Sub SetData(data As DashboardData)
        _data = data
        If data IsNot Nothing Then
            _caption = "NET INCOME · " & data.Range.Caption.ToUpperInvariant()
            AccessibleName = "Net income " & data.Range.Caption
            AccessibleDescription = Formatters.Peso(data.Current.NetIncome)
        End If
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim pad As Integer = UiHelper.Dpi(24)
        Dim w As Integer = Width - pad * 2
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis

        ' Caption (gold, letter-spaced) and the method on the right.
        Dim y As Integer = pad
        UiHelper.DrawSpaced(g, _caption, UiTheme.FontCaption, UiTheme.Gold, pad, y, UiHelper.Dpi(1.8F))
        If _data IsNot Nothing Then
            Dim basis As String = _data.AccountingMethod & " basis"
            Dim bw As Integer = UiHelper.TextWidth(g, basis, UiTheme.FontSmall)
            TextRenderer.DrawText(g, basis, UiTheme.FontSmall, New Point(Width - pad - bw, y), UiTheme.TextOnNavyMuted, one)
        End If
        y += UiTheme.FontCaption.Height + UiHelper.Dpi(8)

        ' Amount + change pill.
        Dim net As Decimal = If(_data Is Nothing, 0D, _data.Current.NetIncome)
        Dim amountText As String = If(_data Is Nothing, "—", Formatters.Peso(net))
        Dim amountH As Integer = UiTheme.FontAmountHero.Height
        TextRenderer.DrawText(g, amountText, UiTheme.FontAmountHero, New Rectangle(pad - UiHelper.Dpi(2), y, w, amountH),
                              If(net < 0, UiTheme.DangerOnNavy, UiTheme.TextOnNavy), one)
        y += amountH + UiHelper.Dpi(4)

        If _data IsNot Nothing Then
            Dim change As Decimal? = Formatters.PercentChange(net, _data.Previous.NetIncome)
            Dim changeText As String = Formatters.ChangeText(change, net)
            Dim changeColor As Color = UiTheme.TextOnNavy
            If change.HasValue AndAlso Math.Round(change.Value, 1) > 0 Then changeColor = UiTheme.SuccessOnNavy
            If change.HasValue AndAlso Math.Round(change.Value, 1) < 0 Then changeColor = UiTheme.DangerOnNavy
            Dim pillTextW As Integer = UiHelper.TextWidth(g, changeText, UiTheme.FontLabel)
            Dim pillH As Integer = UiTheme.FontLabel.Height + UiHelper.Dpi(6)
            Dim pill As New Rectangle(pad, y, pillTextW + UiHelper.Dpi(16), pillH)
            Using path = UiHelper.RoundedRect(pill, pillH / 2.0F)
                Using b As New SolidBrush(UiTheme.ChipOnNavy)
                    g.FillPath(b, path)
                End Using
            End Using
            TextRenderer.DrawText(g, changeText, UiTheme.FontLabel, pill, changeColor,
                                  one Or TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            Dim prevText As String = _data.Range.ComparisonCaption & " (" & Formatters.Peso(_data.Previous.NetIncome) & ")"
            TextRenderer.DrawText(g, prevText, UiTheme.FontSmall,
                                  New Rectangle(pill.Right + UiHelper.Dpi(8), y, Math.Max(0, Width - pad - pill.Right - UiHelper.Dpi(8)), pillH),
                                  UiTheme.TextOnNavyMuted, one Or TextFormatFlags.VerticalCenter)
            y += pillH
        End If

        ' Bottom block: stats row + margin bar.
        Dim statLabelH As Integer = UiTheme.FontSmall.Height
        Dim statValueH As Integer = UiTheme.FontBodyBold.Height
        Dim barH As Integer = UiHelper.Dpi(6)
        Dim bottomBlockH As Integer = statLabelH + UiHelper.Dpi(2) + statValueH + UiHelper.Dpi(12) + barH
        Dim bottomTop As Integer = Height - pad + UiHelper.Dpi(4) - bottomBlockH

        ' Sparkline in the space left between the change row and the stats.
        Dim sparkTop As Integer = y + UiHelper.Dpi(14)
        Dim sparkCaptionH As Integer = UiTheme.FontSmall.Height
        Dim sparkBottom As Integer = bottomTop - UiHelper.Dpi(14) - sparkCaptionH - UiHelper.Dpi(4)
        If _data IsNot Nothing AndAlso sparkBottom - sparkTop >= UiHelper.Dpi(28) AndAlso w >= UiHelper.Dpi(60) Then
            DrawSparkline(g, New Rectangle(pad, sparkTop, w, sparkBottom - sparkTop), _data.Sparkline)
            TextRenderer.DrawText(g, _data.SparklineCaption, UiTheme.FontSmall,
                                  New Rectangle(pad, sparkBottom + UiHelper.Dpi(4), w, sparkCaptionH), UiTheme.TextOnNavyMuted, one)
        End If

        If bottomTop < y + UiHelper.Dpi(8) Then Return   ' tile too short for the stats
        Dim revenue As Decimal = If(_data Is Nothing, 0D, _data.Current.Revenue)
        Dim expenses As Decimal = If(_data Is Nothing, 0D, _data.Current.Expenses)
        Dim margin As Decimal? = If(_data Is Nothing, Nothing, _data.Current.ProfitMargin)
        Dim colW As Integer = w \ 3
        DrawStat(g, "Revenue", If(_data Is Nothing, "—", Formatters.Peso(revenue)), UiTheme.TextOnNavy, New Rectangle(pad, bottomTop, colW - UiHelper.Dpi(8), 0))
        DrawStat(g, "Expenses", If(_data Is Nothing, "—", Formatters.Peso(expenses)), UiTheme.TextOnNavy, New Rectangle(pad + colW, bottomTop, colW - UiHelper.Dpi(8), 0))
        Dim marginText As String = If(margin.HasValue, Math.Round(margin.Value, 1).ToString("#,##0.0", Formatters.Culture) & "%", "—")
        DrawStat(g, "Profit margin", marginText, If(margin.HasValue AndAlso margin.Value < 0, UiTheme.DangerOnNavy, UiTheme.Gold),
                 New Rectangle(pad + colW * 2, bottomTop, w - colW * 2, 0))

        Dim barTop As Integer = bottomTop + statLabelH + UiHelper.Dpi(2) + statValueH + UiHelper.Dpi(12)
        Dim track As New RectangleF(pad, barTop, w, barH)
        Using path = UiHelper.RoundedRect(track, barH / 2.0F)
            Using b As New SolidBrush(UiTheme.TrackOnNavy)
                g.FillPath(b, path)
            End Using
        End Using
        If margin.HasValue AndAlso margin.Value > 0 Then
            Dim fillW As Single = CSng(w * Math.Min(1D, margin.Value / 100D))
            Using path = UiHelper.RoundedRect(New RectangleF(pad, barTop, Math.Max(barH, fillW), barH), barH / 2.0F)
                Using b As New SolidBrush(UiTheme.Gold)
                    g.FillPath(b, path)
                End Using
            End Using
        End If
    End Sub

    Private Shared Sub DrawStat(g As Graphics, label As String, value As String, valueColor As Color, area As Rectangle)
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis
        Dim lh As Integer = UiTheme.FontSmall.Height
        TextRenderer.DrawText(g, label, UiTheme.FontSmall, New Rectangle(area.X, area.Y, area.Width, lh), UiTheme.TextOnNavyMuted, one)
        TextRenderer.DrawText(g, value, UiTheme.FontBodyBold, New Rectangle(area.X, area.Y + lh + UiHelper.Dpi(2), area.Width, UiTheme.FontBodyBold.Height),
                              valueColor, one)
    End Sub

    ''' <summary>Gold line with a soft gold area under it; a faint zero line when values go negative.</summary>
    Private Shared Sub DrawSparkline(g As Graphics, area As Rectangle, points As List(Of ChartPoint))
        If points Is Nothing OrElse points.Count < 2 Then Return
        Dim values = points.Select(Function(p) CDbl(p.NetIncome)).ToArray()
        Dim maxV As Double = Math.Max(0, values.Max())
        Dim minV As Double = Math.Min(0, values.Min())
        If maxV - minV < 0.005 Then maxV = minV + 1
        Dim stepX As Single = CSng(area.Width / (values.Length - 1))
        Dim yOf = Function(v As Double) CSng(area.Bottom - (v - minV) / (maxV - minV) * area.Height)
        Dim pts = values.Select(Function(v, i) New PointF(area.Left + i * stepX, yOf(v))).ToArray()
        Dim zeroY As Single = yOf(0)

        Using path As New GraphicsPath()
            path.AddLine(pts(0).X, zeroY, pts(0).X, pts(0).Y)
            path.AddLines(pts)
            path.AddLine(pts(pts.Length - 1).X, pts(pts.Length - 1).Y, pts(pts.Length - 1).X, zeroY)
            path.CloseFigure()
            Using b As New LinearGradientBrush(New RectangleF(area.X, area.Y - 1, area.Width, area.Height + 2),
                                               Color.FromArgb(110, UiTheme.Gold), Color.FromArgb(10, UiTheme.Gold), LinearGradientMode.Vertical)
                g.FillPath(b, path)
            End Using
        End Using
        If minV < 0 Then
            Using p As New Pen(UiTheme.NavyBorder, 1.0F) With {.DashStyle = DashStyle.Dash}
                g.DrawLine(p, area.Left, zeroY, area.Right, zeroY)
            End Using
        End If
        Using p As New Pen(UiTheme.Gold, Math.Max(1.5F, UiHelper.Dpi(2.0F))) With {.LineJoin = LineJoin.Round}
            g.DrawLines(p, pts)
        End Using
        ' Dot on the latest point (the current period).
        Dim last As PointF = pts(pts.Length - 1)
        Dim r As Single = UiHelper.Dpi(4.0F)
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillEllipse(b, last.X - r, last.Y - r, r * 2, r * 2)
        End Using
        Using p As New Pen(UiTheme.Navy, Math.Max(1.0F, UiHelper.Dpi(1.5F)))
            g.DrawEllipse(p, last.X - r, last.Y - r, r * 2, r * 2)
        End Using
    End Sub

End Class
