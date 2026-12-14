Imports System.ComponentModel
Imports System.IO
Imports System.Windows.Forms.DataVisualization.Charting

''' <summary>
''' The Revenue vs Expenses chart: one navy and one gold column per day, week, month or year
''' (IncomeStatement.ChartBuckets). Same look as the dashboard's trend chart. ToPng gives exports the same picture.
''' </summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public Class ReportChart
    Inherits Chart

    Private Const RevenueName As String = "Revenue"
    Private Const ExpensesName As String = "Expenses"
    Private _buckets As New List(Of ReportBucket)

    Public Sub New()
        BackColor = UiTheme.White
        AntiAliasing = AntiAliasingStyles.All
        TextAntiAliasingQuality = TextAntiAliasingQuality.High
        Dim area As New ChartArea("main") With {.BackColor = UiTheme.White}
        area.Position = New ElementPosition(0, 12, 100, 88)
        With area.AxisX
            .MajorGrid.Enabled = False
            .MajorTickMark.Enabled = False
            .LineColor = UiTheme.CardBorder
            .LabelStyle.Font = UiTheme.FontSmall
            .LabelStyle.ForeColor = UiTheme.TextMuted
            .IsLabelAutoFit = False
        End With
        With area.AxisY
            .MajorGrid.LineColor = UiTheme.TrackOnWhite
            .MajorGrid.LineDashStyle = ChartDashStyle.Dash
            .MajorTickMark.Enabled = False
            .LineWidth = 0
            .IsStartedFromZero = True
            .LabelStyle.Font = UiTheme.FontSmall
            .LabelStyle.ForeColor = UiTheme.TextMuted
        End With
        ChartAreas.Add(area)
        Legends.Add(New Legend("legend") With {
            .Docking = Docking.Top, .Alignment = StringAlignment.Far, .BackColor = UiTheme.White, .Font = UiTheme.FontSmall,
            .ForeColor = UiTheme.TextMuted, .IsDockedInsideChartArea = False, .Position = New ElementPosition(50, 0, 50, 11)})
        For Each s In {Tuple.Create(RevenueName, UiTheme.Navy), Tuple.Create(ExpensesName, UiTheme.Gold)}
            Dim columns As New Series(s.Item1) With {
                .ChartType = SeriesChartType.Column, .ChartArea = "main", .Legend = "legend", .Color = s.Item2,
                .BorderColor = UiTheme.White, .BorderWidth = 1, .XValueType = ChartValueType.String}
            columns("PointWidth") = "0.7"
            columns("DrawSideBySide") = "True"
            columns("MaxPixelPointWidth") = "44"
            Series.Add(columns)
        Next
        AddHandler GetToolTipText, AddressOf PointToolTip
    End Sub

    Public Sub ShowReport(st As IncomeStatement)
        _buckets = If(st Is Nothing, New List(Of ReportBucket), st.ChartBuckets())
        Dim revenue As Series = Series(RevenueName), expenses As Series = Series(ExpensesName)
        revenue.Points.Clear()
        expenses.Points.Clear()
        ChartAreas("main").AxisX.CustomLabels.Clear()
        Dim peak As Decimal = 0D
        ' At most 8 labels along the bottom; the first column always has one.
        Dim stepSize As Integer = Math.Max(1, CInt(Math.Ceiling(_buckets.Count / 8.0R)))
        For i As Integer = 0 To _buckets.Count - 1
            Dim b As ReportBucket = _buckets(i)
            revenue.Points.AddXY(b.Label, b.Revenue)
            expenses.Points.AddXY(b.Label, b.Expenses)
            peak = Math.Max(peak, Math.Max(Math.Abs(b.Revenue), Math.Abs(b.Expenses)))
            If i Mod stepSize = 0 Then
                ChartAreas("main").AxisX.CustomLabels.Add(i + 1 - stepSize / 2.0R, i + 1 + stepSize / 2.0R, b.Label)
            End If
        Next
        ChartAreas("main").AxisY.LabelStyle.Format = If(peak >= 10000D, "₱#,##0,K;-₱#,##0,K;₱0", "₱#,##0")
    End Sub

    Private Sub PointToolTip(sender As Object, e As ToolTipEventArgs)
        If e.HitTestResult.ChartElementType <> ChartElementType.DataPoint Then Return
        Dim i As Integer = e.HitTestResult.PointIndex
        If i < 0 OrElse i >= _buckets.Count Then Return
        Dim b As ReportBucket = _buckets(i)
        e.Text = ReportPeriods.DatesText(b.First, b.ToExclusive.AddDays(-1)) & vbLf &
                 "Revenue:     " & Formatters.Peso(b.Revenue) & vbLf &
                 "Expenses:    " & Formatters.Peso(b.Expenses) & vbLf &
                 "Difference:  " & Formatters.Peso(b.Revenue - b.Expenses)
    End Sub

    ''' <summary>The report's chart as a PNG for Excel, PDF and print. Call on the UI thread.</summary>
    Public Shared Function ToPng(st As IncomeStatement) As Byte()
        Using c As New ReportChart() With {.Size = New Size(UiHelper.Dpi(900), UiHelper.Dpi(255))}
            c.ShowReport(st)
            Using ms As New MemoryStream()
                c.SaveImage(ms, ChartImageFormat.Png)
                Return ms.ToArray()
            End Using
        End Using
    End Function

    ''' <summary>The WinForms Chart throws when it is given a zero size (first layout, minimized window).</summary>
    Protected Overrides Sub SetBoundsCore(x As Integer, y As Integer, width As Integer, height As Integer, specified As BoundsSpecified)
        MyBase.SetBoundsCore(x, y, Math.Max(1, width), Math.Max(1, height), specified)
    End Sub

End Class
