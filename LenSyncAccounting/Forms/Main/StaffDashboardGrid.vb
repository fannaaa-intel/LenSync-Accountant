Imports System.ComponentModel

''' <summary>
''' The staff dashboard's tiles (revision 4, S1), shown by ucDashboard instead of the administrator's grid:
'''   row 1     Today's overview: Revenue Today, Expenses Today, Pending transactions, My expenses waiting for approval
'''   rows 2-3  My recent transactions (2 cols × 2 rows) | Revenue vs Expenses today + Top 3 services today
'''                                                      | Notifications: what the administrator decided
''' Totals are approved amounts; what is pending stands under them and is never added. Net income isn't shown or loaded.
''' </summary>
<ToolboxItem(False), DesignerCategory("Code")>
Public Class StaffDashboardGrid
    Inherits TableLayoutPanel

    ''' <summary>Everything fits at 1366×768 without scrolling.</summary>
    Public Const MinHeight96 As Integer = 520
    Private Const NoticeRowHeight96 As Integer = 40

    Public Event NavigateRequested(screen As AppScreen, context As String)
    ''' <summary>The Pending transactions tile was clicked (the dashboard asks which list when there are several).</summary>
    Public Event PendingClicked(anchor As Control)
    ''' <summary>An approved item's notification was clicked: open its record.</summary>
    Public Event NoticeOpened(notice As DecisionNotice)

    Private ReadOnly kpiRevenue As New KpiTile()
    Private ReadOnly kpiExpenses As New KpiTile()
    Private ReadOnly kpiPending As New KpiTile()
    Private ReadOnly kpiMine As New KpiTile()
    Private ReadOnly tileChart As New DashboardTile()
    Private ReadOnly chartToday As New ReportChart()
    Private ReadOnly emptyChart As New EmptyState()
    Private ReadOnly tileTop As New DashboardTile()
    Private ReadOnly barsTop As New RankingBars()
    Private ReadOnly emptyTop As New EmptyState()
    Private ReadOnly tileNotices As New DashboardTile()
    Private ReadOnly pnlNotices As New Panel()
    Private ReadOnly emptyNotices As New EmptyState()
    Private ReadOnly noticeRows As New List(Of ActionRow)

    ''' <summary>tileRecent is the dashboard's own list tile: search results show in it too.</summary>
    Public Sub New(tileRecent As DashboardTile)
        Dock = DockStyle.Fill
        BackColor = UiTheme.PageBackground
        Margin = Padding.Empty
        Padding = Padding.Empty
        ColumnCount = 4
        RowCount = 3
        For i As Integer = 0 To 3
            ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 25.0F))
        Next
        ' The overview keeps its height; a bigger window gives the room to the lists and charts.
        RowStyles.Add(New RowStyle(SizeType.Absolute, UiHelper.Dpi(140)))
        RowStyles.Add(New RowStyle(SizeType.Percent, 51.0F))
        RowStyles.Add(New RowStyle(SizeType.Percent, 49.0F))
        UiHelper.SetDoubleBuffered(Me)

        kpiRevenue.SetContent("Revenue Today", Icons.Income)
        kpiExpenses.SetContent("Expenses Today", Icons.Expenses)
        kpiPending.SetContent("Pending transactions", Icons.CheckList)
        kpiMine.SetContent("My expenses waiting for approval", Icons.History)
        kpiMine.Highlight = True
        AddHandler kpiRevenue.Click, Sub(s, e) RaiseEvent NavigateRequested(AppScreen.Income, NavContexts.WithPeriod(NavContexts.RevenueTile, DashboardPeriod.Today))
        AddHandler kpiExpenses.Click, Sub(s, e) RaiseEvent NavigateRequested(AppScreen.Expenses, NavContexts.WithPeriod(NavContexts.ExpensesTile, DashboardPeriod.Today))
        AddHandler kpiPending.Click, Sub(s, e) RaiseEvent PendingClicked(kpiPending)
        AddHandler kpiMine.Click, Sub(s, e) RaiseEvent NavigateRequested(AppScreen.Expenses, NavContexts.MyPendingExpenses)

        tileChart.Title = "Revenue vs Expenses"
        tileTop.Title = "Top 3 services"
        tileNotices.Title = "Notifications"
        For Each t In {tileChart, tileTop}
            t.Note = "Today"
        Next
        For Each c As Control In New Control() {chartToday, emptyChart, barsTop, emptyTop, pnlNotices, emptyNotices}
            c.Dock = DockStyle.Fill
        Next
        tileChart.Controls.AddRange({chartToday, emptyChart})
        tileTop.Controls.AddRange({barsTop, emptyTop})
        pnlNotices.BackColor = UiTheme.White
        AddHandler pnlNotices.Layout, Sub(s, e) ArrangeNotices()
        tileNotices.Controls.AddRange({pnlNotices, emptyNotices})

        Dim gap As New Padding(UiHelper.Dpi(UiTheme.TileGap) \ 2)
        For Each c As Control In New Control() {kpiRevenue, kpiExpenses, kpiPending, kpiMine, tileRecent, tileChart, tileTop, tileNotices}
            c.Dock = DockStyle.Fill
            c.Margin = gap
        Next
        Controls.Add(kpiRevenue, 0, 0)
        Controls.Add(kpiExpenses, 1, 0)
        Controls.Add(kpiPending, 2, 0)
        Controls.Add(kpiMine, 3, 0)
        Controls.Add(tileRecent, 0, 1)
        SetColumnSpan(tileRecent, 2)
        SetRowSpan(tileRecent, 2)
        Controls.Add(tileChart, 2, 1)
        Controls.Add(tileTop, 3, 1)
        Controls.Add(tileNotices, 2, 2)
        SetColumnSpan(tileNotices, 2)
        Dim order As Control() = {kpiRevenue, kpiExpenses, kpiPending, kpiMine, tileRecent, tileNotices}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        ShowPlaceholder("Loading…")
    End Sub

    ''' <summary>Before the first load ("Loading…") or after it failed ("Not loaded").</summary>
    Public Sub ShowPlaceholder(text As String)
        For Each k In {kpiRevenue, kpiExpenses, kpiPending, kpiMine}
            k.SetValues("—", text, UiTheme.TextMuted)
        Next
        For Each x In {emptyChart, emptyTop, emptyNotices}
            x.SetContent(Icons.Refresh, text, "")
        Next
        ShowEmpty(chartToday, emptyChart, True)
        ShowEmpty(barsTop, emptyTop, True)
        ShowEmpty(pnlNotices, emptyNotices, True)
    End Sub

    Private Shared Sub ShowEmpty(content As Control, placeholder As EmptyState, empty As Boolean)
        placeholder.Visible = empty
        content.Visible = Not empty
    End Sub

    Public Sub ShowData(d As StaffDashboardData)
        kpiRevenue.SetValues(Formatters.Peso(d.Revenue), PendingText(d.PendingRevenue), If(d.PendingRevenue <> 0D, UiTheme.DarkGold, UiTheme.TextMuted))
        kpiExpenses.SetValues(Formatters.Peso(d.Expenses), PendingText(d.PendingExpenses), If(d.PendingExpenses <> 0D, UiTheme.DarkGold, UiTheme.TextMuted))
        Dim w As AttentionCounts = d.Waiting
        kpiPending.SetValues(w.WaitingForApproval.ToString("#,##0", Formatters.Culture),
                             If(w.WaitingForApproval = 0, "Nothing is waiting", $"{w.UnverifiedRevenue} income · {w.UnverifiedExpenses} expense" & PaymentsText(w.UnverifiedPayments)),
                             UiTheme.TextMuted)
        kpiMine.SetValues(d.MyPendingExpenses.ToString("#,##0", Formatters.Culture),
                          If(d.MyPendingExpenses > 0, Formatters.Peso(d.MyPendingAmount), If(d.MyPendingPayments > 0, "", "Nothing of yours is waiting")), UiTheme.DarkGold,
                          If(d.MyPendingPayments > 0, $"and {Formatters.Count(d.MyPendingPayments, "payment", "payments")}", ""))

        Dim nothingApproved As Boolean = d.Revenue = 0D AndAlso d.Expenses = 0D
        If nothingApproved Then
            Dim waiting As New List(Of String)
            If d.PendingRevenue <> 0D Then waiting.Add(Formatters.Peso(d.PendingRevenue) & " revenue")
            If d.PendingExpenses <> 0D Then waiting.Add(Formatters.Peso(d.PendingExpenses) & " expenses")
            If waiting.Count > 0 Then
                emptyChart.SetContent(Icons.History, "Nothing approved yet today", String.Join(" and ", waiting) & " waiting for the administrator")
            Else
                emptyChart.SetContent(Icons.Calendar, "Nothing recorded yet today", "Today's revenue and expenses show here once approved.")
            End If
        Else
            chartToday.ShowBuckets(New List(Of ReportBucket) From {
                New ReportBucket With {.Label = "Today", .First = d.Today, .ToExclusive = d.Today.AddDays(1), .Revenue = d.Revenue, .Expenses = d.Expenses}})
        End If
        ShowEmpty(chartToday, emptyChart, nothingApproved)

        barsTop.SetItems(d.TopServices, "")
        emptyTop.SetContent(Icons.Tag, "No services yet today", "The best sellers show here once today's payments are approved.")
        ShowEmpty(barsTop, emptyTop, d.TopServices.Count = 0)

        ShowNotices(d.Notices)
    End Sub

    ''' <summary>"₱3,500.00 pending", under a total and never part of it.</summary>
    Private Shared Function PendingText(amount As Decimal) As String
        Return If(amount = 0D, "nothing pending", Formatters.Peso(amount) & " pending")
    End Function

    Private Shared Function PaymentsText(count As Integer) As String
        Return If(count = 0, "", $" · {count} payment" & If(count = 1, "", "s"))
    End Function

    Private Sub ShowNotices(notices As List(Of DecisionNotice))
        For Each r In noticeRows
            r.Dispose()
        Next
        noticeRows.Clear()
        For Each n In notices
            Dim notice As DecisionNotice = n
            Dim row As New ActionRow()
            Dim what As String = $"{n.Name}  ·  {Formatters.Peso(n.Amount)}"
            If n.IsRejected Then
                row.SetContent($"{n.RefNo} was rejected: {n.Reason}", Icons.Warning, what & "  ·  click to correct it", "", ActionRow.RowTone.Danger)
            Else
                row.SetContent($"{n.RefNo} was approved", Icons.CheckList, what & "  ·  " & n.DecidedAt.ToString("MMM d, h:mm tt", Formatters.Culture), "", ActionRow.RowTone.Success)
            End If
            AddHandler row.Click,
                Sub(s, e)
                    If notice.IsRejected Then
                        RaiseEvent NavigateRequested(AppScreen.Expenses, If(notice.IsBillPayment, NavContexts.MyRejectedPayments, NavContexts.MyRejectedExpenses))
                    Else
                        RaiseEvent NoticeOpened(notice)
                    End If
                End Sub
            noticeRows.Add(row)
            pnlNotices.Controls.Add(row)
        Next
        emptyNotices.SetContent(Icons.Bell, "No notifications yet", "You'll see here when the administrator approves or rejects something you added.")
        ShowEmpty(pnlNotices, emptyNotices, notices.Count = 0)
        ArrangeNotices()
    End Sub

    ''' <summary>The newest ones that fit whole; the rest are in Payables.</summary>
    Private Sub ArrangeNotices()
        Dim minH As Integer = UiHelper.Dpi(NoticeRowHeight96)
        Dim fit As Integer = Math.Max(1, pnlNotices.ClientSize.Height \ minH)
        Dim h As Integer = Math.Min(UiHelper.Dpi(52), pnlNotices.ClientSize.Height \ Math.Max(1, Math.Min(fit, Math.Max(1, noticeRows.Count))))
        For i As Integer = 0 To noticeRows.Count - 1
            noticeRows(i).Visible = i < fit
            noticeRows(i).TabIndex = i
            noticeRows(i).Bounds = New Rectangle(0, i * h, pnlNotices.ClientSize.Width, h)
        Next
    End Sub

End Class
