Imports System.IO
Imports System.Runtime.Serialization
Imports System.Runtime.Serialization.Json
Imports System.Text
Imports MySql.Data.MySqlClient

''' <summary>
''' THE calculation of Revenue, Cost of Services, Operating Expenses, Gross Profit and Net Income for a date range
''' (docs/REPORT_RULES.md). The dashboard, the Income / Expense summary cards and the Financial Reports Income
''' Statement all come through here and read the same facts (ReportRules.FactsSql), so the same dates always give
''' the same numbers. Also: drill-downs, excluded items, closed-period check, and report history (save, list,
''' reopen exactly as saved). Call off the UI thread.
''' Totals (GetDailyTotals / GetTotals) are open to every logged-in user (the dashboard); the Income Statement,
''' drill-downs and history are administrator only and refused here too (ActionRefusedException).
''' </summary>
Public NotInheritable Class FinancialService

    Private Sub New()
    End Sub

    ''' <summary>report_history / audit_log table name.</summary>
    Public Const HistoryTable As String = "report_history"
    Private Const HistoryLimit As Integer = 500

#Region "Basis"

    ''' <summary>
    ''' Accrual needs revenue data LenSync doesn't have yet (REPORT_RULES.md §3). Expenses are ready for it
    ''' (ReportRules.ExpenseFactsSql(Accrual)); since Phase 7.5 cash-basis expenses are dated by their payments.
    ''' </summary>
    Public Const AccrualAvailable As Boolean = False

    Public Const AccrualUnavailableNote As String =
        "Accrual basis isn't available yet: Billing sends payments, not a complete list of invoices."

    ''' <summary>
    ''' The basis every total uses, from studio_settings.accounting_method. Always Cash while accrual isn't
    ''' available, so the dashboard, the summary cards and Financial Reports never disagree.
    ''' </summary>
    Public Shared Function Basis(settingValue As String) As AccountingMethod
        Dim requested As AccountingMethod = ReportRules.ParseMethod(settingValue)
        Return If(AccrualAvailable, requested, AccountingMethod.Cash)
    End Function

#End Region

#Region "Totals (dashboard, summary cards)"

    ''' <summary>Every fact that counts in [fromDate, toExclusive). Uses the caller's open connection.</summary>
    Public Shared Function GetFacts(conn As MySqlConnection, method As AccountingMethod,
                                    fromDate As Date, toExclusive As Date) As List(Of ReportFact)
        Dim list As New List(Of ReportFact)
        Using cmd As New MySqlCommand(ReportRules.FactsSql(method) & " ORDER BY fact_date, ref_no, line_id", conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(ReadFact(r))
                End While
            End Using
        End Using
        Return list
    End Function

    Private Shared Function ReadFact(r As MySqlDataReader) As ReportFact
        Return New ReportFact With {
            .FactDate = Convert.ToDateTime(r("fact_date")).Date,
            .Kind = Convert.ToString(r("kind")),
            .AccountId = Convert.ToInt32(r("account_id")),
            .Amount = Convert.ToDecimal(r("amount")),
            .Source = Convert.ToString(r("source")),
            .SourceId = Convert.ToInt32(r("source_id")),
            .LineId = Convert.ToInt32(r("line_id")),
            .RefNo = ColText(r, "ref_no"),
            .GroupName = ColText(r, "group_name"),
            .Description = ColText(r, "description"),
            .Party = ColText(r, "party")}
    End Function

    Private Shared Function ColText(r As MySqlDataReader, column As String) As String
        Dim v As Object = r(column)
        Return If(IsDBNull(v), "", Convert.ToString(v))
    End Function

    ''' <summary>Totals per day and kind for [fromDate, toExclusive). Uses the caller's open connection.</summary>
    Public Shared Function GetDailyTotals(conn As MySqlConnection, method As AccountingMethod,
                                          fromDate As Date, toExclusive As Date) As List(Of DailyTotal)
        Dim sql As String = "SELECT f.fact_date, f.kind, SUM(f.amount) AS amount FROM (" & ReportRules.FactsSql(method) & ") f " &
                            "GROUP BY f.fact_date, f.kind"
        Dim list As New List(Of DailyTotal)
        Using cmd As New MySqlCommand(sql, conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New DailyTotal With {
                        .Day = Convert.ToDateTime(r("fact_date")).Date,
                        .Kind = Convert.ToString(r("kind")),
                        .Amount = Convert.ToDecimal(r("amount"))})
                End While
            End Using
        End Using
        Return list
    End Function

    ''' <summary>Adds up daily totals inside [fromDate, toExclusive).</summary>
    Public Shared Function Sum(days As IEnumerable(Of DailyTotal), fromDate As Date, toExclusive As Date) As PeriodTotals
        Dim t As New PeriodTotals()
        For Each d In days
            If d.Day < fromDate OrElse d.Day >= toExclusive Then Continue For
            Add(t, d.Kind, d.Amount)
        Next
        Return t
    End Function

    ''' <summary>Adds up facts (any order) into Revenue / Cost of Services / Operating Expenses.</summary>
    Public Shared Function Sum(facts As IEnumerable(Of ReportFact)) As PeriodTotals
        Dim t As New PeriodTotals()
        For Each f In facts
            Add(t, f.Kind, f.Amount)
        Next
        Return t
    End Function

    Private Shared Sub Add(t As PeriodTotals, kind As String, amount As Decimal)
        Select Case kind
            Case ReportRules.KindRevenue : t.Revenue += amount
            Case ReportRules.KindCostOfServices : t.CostOfServices += amount
            Case ReportRules.KindOperatingExpense : t.OperatingExpenses += amount
        End Select
    End Sub

    ''' <summary>Totals for [fromDate, toExclusive) on its own connection.</summary>
    Public Shared Function GetTotals(method As AccountingMethod, fromDate As Date, toExclusive As Date) As PeriodTotals
        Using conn = Db.GetConnection()
            Return Sum(GetDailyTotals(conn, method, fromDate, toExclusive), fromDate, toExclusive)
        End Using
    End Function

#End Region

#Region "Income Statement"

    ''' <summary>Administrator only (Financial Reports). Throws ActionRefusedException otherwise.</summary>
    Public Shared Sub RequireAdmin()
        If Not Session.IsLoggedIn OrElse Not Session.IsAdmin Then
            Throw New ActionRefusedException("Financial Reports are available to the studio's administrator (owner) only.")
        End If
    End Sub

    ''' <summary>What Generate needs besides the dates.</summary>
    Public Class StatementOptions
        ''' <summary>IncomeStatement.ReportTypeName or ComparisonTypeName (used by BuildReport and Generate).</summary>
        Public Property ReportType As String = IncomeStatement.ReportTypeName
        Public Property PeriodType As ReportPeriodType = ReportPeriodType.Custom
        Public Property StartDate As Date
        ''' <summary>Last day included.</summary>
        Public Property EndDate As Date
        ''' <summary>studio_settings.accounting_method text.</summary>
        Public Property RequestedMethod As String = "Cash"
        Public Property FiscalStartMonth As Integer = 1
        Public Property FiscalStartDay As Integer = 1
    End Class

    ''' <summary>Options from studio_settings for a period (reads the database).</summary>
    Public Shared Function OptionsFor(periodType As ReportPeriodType, startDate As Date, endDate As Date,
                                      Optional reportType As String = IncomeStatement.ReportTypeName) As StatementOptions
        Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
        s.Logo?.Dispose()
        Return New StatementOptions With {
            .ReportType = reportType, .PeriodType = periodType, .StartDate = startDate.Date, .EndDate = endDate.Date,
            .RequestedMethod = s.AccountingMethod, .FiscalStartMonth = s.FiscalYearStartMonth, .FiscalStartDay = s.FiscalYearStartDay}
    End Function

    ''' <summary>Computes the Income Statement (not saved). Administrator only.</summary>
    Public Shared Function BuildIncomeStatement(o As StatementOptions) As IncomeStatement
        Return Build(o, IncomeStatement.ReportTypeName)
    End Function

    ''' <summary>Computes the report o.ReportType names (not saved). Administrator only.</summary>
    Public Shared Function BuildReport(o As StatementOptions) As IncomeStatement
        Return Build(o, o.ReportType)
    End Function

    ''' <summary>Both reports: the same facts, totals and left-out items; only the lines differ.</summary>
    Private Shared Function Build(o As StatementOptions, reportType As String) As IncomeStatement
        RequireAdmin()
        If reportType <> IncomeStatement.ReportTypeName AndAlso reportType <> IncomeStatement.ComparisonTypeName Then
            Throw New ArgumentException("Unknown report type: " & reportType)
        End If
        If o.EndDate < o.StartDate Then Throw New ActionRefusedException("The End date is before the Start date. Choose an End date on or after the Start date.")
        Dim st As New IncomeStatement With {
            .ReportType = reportType, .PeriodType = o.PeriodType, .StartDate = o.StartDate.Date, .EndDate = o.EndDate.Date,
            .Basis = Basis(o.RequestedMethod), .RequestedBasis = ReportRules.ParseMethod(o.RequestedMethod),
            .GeneratedAt = DateTime.Now,
            .GeneratedBy = If(Session.IsLoggedIn, Session.CurrentUser.FullName, ""),
            .PeriodLabel = ReportPeriods.Describe(o.PeriodType, o.StartDate.Date, o.EndDate.Date, o.FiscalStartMonth, o.FiscalStartDay)}
        Using conn = Db.GetConnection()
            st.Facts = GetFacts(conn, st.Basis, st.StartDate, st.ToExclusive)
            Dim accounts As Dictionary(Of Integer, AccountInfo) = LoadAccounts(conn)
            SetTotals(st)
            If st.IsComparison Then BuildComparisonLines(st, accounts) Else BuildLines(st, accounts)
            Dim excluded As List(Of ExcludedItem) = ReadExcluded(conn, st.Basis, st.StartDate, st.ToExclusive)
            st.Excluded = Summarize(excluded)
            st.ClosedPeriods = ReadClosedPeriods(conn, st.StartDate, st.EndDate)
        End Using
        Return st
    End Function

    Private Class AccountInfo
        Public Id As Integer
        Public Type As String = ""
        Public Code As String = ""
        Public Label As String = ""
        Public SortOrder As Integer
    End Class

    ''' <summary>Ledger accounts with the category name the studio uses for them (else the account name).</summary>
    Private Shared Function LoadAccounts(conn As MySqlConnection) As Dictionary(Of Integer, AccountInfo)
        Const sql As String =
            "SELECT la.id, la.account_type, la.code, COALESCE(rc.name, ec.name, la.name) AS label, la.sort_order " &
            "FROM ledger_accounts la " &
            "LEFT JOIN revenue_categories rc ON rc.account_id = la.id " &
            "LEFT JOIN expense_categories ec ON ec.account_id = la.id"
        Dim map As New Dictionary(Of Integer, AccountInfo)
        Using cmd As New MySqlCommand(sql, conn)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    Dim a As New AccountInfo With {
                        .Id = Convert.ToInt32(r("id")), .Type = Convert.ToString(r("account_type")), .Code = Convert.ToString(r("code")),
                        .Label = Convert.ToString(r("label")), .SortOrder = Convert.ToInt32(r("sort_order"))}
                    map(a.Id) = a
                End While
            End Using
        End Using
        Return map
    End Function

    ' Line keys (stable; drill-down and tests use them).
    Public Const KeyTotalRevenue As String = "TOTAL:REV"
    Public Const KeyTotalCost As String = "TOTAL:COS"
    Public Const KeyGrossProfit As String = "GROSS"
    Public Const KeyTotalOpex As String = "TOTAL:OPX"
    Public Const KeyNetIncome As String = "NET"
    ''' <summary>Revenue vs Expenses: Cost of Services + Operating Expenses.</summary>
    Public Const KeyTotalExpenses As String = "TOTAL:EXP"
    Private Const JournalGroup As String = "Journal adjustments"

    Private Shared Function SectionPrefix(kind As String) As String
        Select Case kind
            Case ReportRules.KindRevenue : Return "REV"
            Case ReportRules.KindCostOfServices : Return "COS"
            Case Else : Return "OPX"
        End Select
    End Function

    Public Shared Function AccountKey(kind As String, accountId As Integer) As String
        Return SectionPrefix(kind) & ":" & accountId.ToString(Globalization.CultureInfo.InvariantCulture)
    End Function

    Public Shared Function ServiceKey(accountId As Integer, service As String) As String
        Return "REV:" & accountId.ToString(Globalization.CultureInfo.InvariantCulture) & ":SVC:" & service
    End Function

    Public Shared Function JournalKey(accountId As Integer) As String
        Return "REV:" & accountId.ToString(Globalization.CultureInfo.InvariantCulture) & ":JE"
    End Function

    Private Shared Sub SetTotals(st As IncomeStatement)
        Dim totals As PeriodTotals = Sum(st.Facts)
        st.TotalRevenue = totals.Revenue
        st.CostOfServices = totals.CostOfServices
        st.GrossProfit = totals.Revenue - totals.CostOfServices
        st.OperatingExpenses = totals.OperatingExpenses
        st.NetIncome = st.GrossProfit - totals.OperatingExpenses
    End Sub

    ''' <summary>Revenue vs Expenses (REPORT_RULES.md §5a): revenue by category, expenses by category, the difference.</summary>
    Private Shared Sub BuildComparisonLines(st As IncomeStatement, accounts As Dictionary(Of Integer, AccountInfo))
        Dim lines As List(Of StatementLine) = st.Lines
        lines.Clear()
        For Each revenueSide In {True, False}
            Dim isRevenue As Boolean = revenueSide
            Dim total As Decimal = If(isRevenue, st.TotalRevenue, st.TotalExpenses)
            Dim prefix As String = If(isRevenue, "REV", "EXP")
            Dim facts As List(Of ReportFact) = st.Facts.Where(Function(f) (f.Kind = ReportRules.KindRevenue) = isRevenue).ToList()
            lines.Add(New StatementLine With {.Key = "HEAD:" & prefix, .Kind = StatementLineKind.SectionHeader, .Label = If(isRevenue, "Revenue", "Expenses")})
            If facts.Count = 0 Then
                lines.Add(New StatementLine With {.Key = "EMPTY:" & prefix, .Kind = StatementLineKind.Empty, .Label = "None in this period"})
            End If
            For Each g In facts.GroupBy(Function(f) New With {Key f.Kind, Key f.AccountId}).
                    OrderBy(Function(x) If(x.Key.Kind = ReportRules.KindOperatingExpense, 1, 0)).
                    ThenBy(Function(x) Lookup(accounts, x.Key.AccountId).SortOrder).ThenBy(Function(x) Lookup(accounts, x.Key.AccountId).Code)
                Dim amount As Decimal = g.Sum(Function(f) f.Amount)
                lines.Add(New StatementLine With {
                    .Key = AccountKey(g.Key.Kind, g.Key.AccountId), .Kind = StatementLineKind.Detail, .Section = g.Key.Kind,
                    .Label = Lookup(accounts, g.Key.AccountId).Label, .Amount = amount,
                    .PercentOfRevenue = If(total = 0D, CType(Nothing, Decimal?), amount / total), .FactCount = g.Count(), .AccountId = g.Key.AccountId})
            Next
            lines.Add(New StatementLine With {
                .Key = If(isRevenue, KeyTotalRevenue, KeyTotalExpenses), .Kind = StatementLineKind.Subtotal, .Label = If(isRevenue, "Total Revenue", "Total Expenses"),
                .Amount = total, .PercentOfRevenue = If(total = 0D, CType(Nothing, Decimal?), 1D), .FactCount = facts.Count})
        Next
        lines.Add(New StatementLine With {.Key = KeyNetIncome, .Kind = StatementLineKind.NetIncome, .Label = "Difference (Revenue − Expenses)",
                                          .Amount = st.NetIncome, .FactCount = st.Facts.Count})
    End Sub

    ''' <summary>Revenue → Total Revenue → Cost of Services → Gross Profit → Operating Expenses → Net Income/Loss.</summary>
    Private Shared Sub BuildLines(st As IncomeStatement, accounts As Dictionary(Of Integer, AccountInfo))
        Dim revenue As Decimal = st.TotalRevenue
        Dim pct = Function(amount As Decimal) As Decimal?
                      If revenue = 0D Then Return Nothing
                      Return amount / revenue
                  End Function
        Dim lines As List(Of StatementLine) = st.Lines
        lines.Clear()

        For Each section In {Tuple.Create(ReportRules.KindRevenue, "Revenue", "Total Revenue", KeyTotalRevenue),
                             Tuple.Create(ReportRules.KindCostOfServices, "Cost of Services", "Total Cost of Services", KeyTotalCost),
                             Tuple.Create(ReportRules.KindOperatingExpense, "Operating Expenses", "Total Operating Expenses", KeyTotalOpex)}
            Dim kind As String = section.Item1
            lines.Add(New StatementLine With {.Key = "HEAD:" & SectionPrefix(kind), .Kind = StatementLineKind.SectionHeader, .Section = kind, .Label = section.Item2})
            Dim facts As List(Of ReportFact) = st.Facts.Where(Function(f) f.Kind = kind).ToList()
            Dim byAccount = facts.GroupBy(Function(f) f.AccountId).
                Select(Function(g) New With {.Account = Lookup(accounts, g.Key), .Facts = g.ToList()}).
                OrderBy(Function(x) x.Account.SortOrder).ThenBy(Function(x) x.Account.Code).ToList()
            If byAccount.Count = 0 Then
                lines.Add(New StatementLine With {.Key = "EMPTY:" & SectionPrefix(kind), .Kind = StatementLineKind.Empty, .Section = kind, .Label = "None in this period"})
            End If
            For Each acc In byAccount
                Dim amount As Decimal = acc.Facts.Sum(Function(f) f.Amount)
                lines.Add(New StatementLine With {
                    .Key = AccountKey(kind, acc.Account.Id), .Kind = StatementLineKind.Detail, .Section = kind, .Label = acc.Account.Label,
                    .Amount = amount, .PercentOfRevenue = pct(amount), .FactCount = acc.Facts.Count, .AccountId = acc.Account.Id})
                If kind <> ReportRules.KindRevenue Then Continue For
                ' Revenue: the services under each category, then journal adjustments on that account.
                Dim services = acc.Facts.Where(Function(f) f.Source = ReportRules.SourceIncome).
                    GroupBy(Function(f) f.GroupName, StringComparer.OrdinalIgnoreCase).
                    Select(Function(g) New With {.Name = g.First().GroupName, .Amount = g.Sum(Function(f) f.Amount), .Count = g.Count()}).
                    OrderByDescending(Function(x) x.Amount).ThenBy(Function(x) x.Name, StringComparer.OrdinalIgnoreCase).ToList()
                For Each s In services
                    lines.Add(New StatementLine With {
                        .Key = ServiceKey(acc.Account.Id, s.Name), .Kind = StatementLineKind.SubDetail, .Section = kind, .Label = s.Name,
                        .Amount = s.Amount, .PercentOfRevenue = pct(s.Amount), .FactCount = s.Count, .AccountId = acc.Account.Id})
                Next
                Dim journal = acc.Facts.Where(Function(f) f.Source = ReportRules.SourceJournal).ToList()
                If journal.Count > 0 AndAlso services.Count > 0 Then
                    Dim j As Decimal = journal.Sum(Function(f) f.Amount)
                    lines.Add(New StatementLine With {
                        .Key = JournalKey(acc.Account.Id), .Kind = StatementLineKind.SubDetail, .Section = kind, .Label = JournalGroup,
                        .Amount = j, .PercentOfRevenue = pct(j), .FactCount = journal.Count, .AccountId = acc.Account.Id})
                End If
            Next
            Dim total As Decimal = facts.Sum(Function(f) f.Amount)
            lines.Add(New StatementLine With {.Key = section.Item4, .Kind = StatementLineKind.Subtotal, .Section = kind, .Label = section.Item3,
                                              .Amount = total, .PercentOfRevenue = pct(total), .FactCount = facts.Count})
            If kind = ReportRules.KindCostOfServices Then
                lines.Add(New StatementLine With {.Key = KeyGrossProfit, .Kind = StatementLineKind.GrossProfit, .Label = "Gross Profit",
                                                  .Amount = st.GrossProfit, .PercentOfRevenue = pct(st.GrossProfit),
                                                  .FactCount = st.Facts.Where(Function(f) f.Kind <> ReportRules.KindOperatingExpense).Count()})
            End If
        Next
        lines.Add(New StatementLine With {.Key = KeyNetIncome, .Kind = StatementLineKind.NetIncome,
                                          .Label = If(st.NetIncome < 0D, "Net Loss", "Net Income"),
                                          .Amount = st.NetIncome, .PercentOfRevenue = pct(st.NetIncome), .FactCount = st.Facts.Count})
    End Sub

    Private Shared Function Lookup(accounts As Dictionary(Of Integer, AccountInfo), id As Integer) As AccountInfo
        Dim a As AccountInfo = Nothing
        If accounts.TryGetValue(id, a) Then Return a
        Return New AccountInfo With {.Id = id, .Label = "Account #" & id.ToString(Globalization.CultureInfo.InvariantCulture), .SortOrder = Integer.MaxValue}
    End Function

#End Region

#Region "Drill-down"

    ''' <summary>
    ''' The facts behind a line, read again from the database for the statement's dates (live report). Expense
    ''' facts are negative under Gross Profit and Net Income, so the rows always add up to the line amount.
    ''' Administrator only.
    ''' </summary>
    Public Shared Function GetDrillDown(st As IncomeStatement, key As String) As List(Of ReportFact)
        RequireAdmin()
        Dim filter As String = Nothing
        Dim params As New List(Of Tuple(Of String, Object))
        If Not TryLineFilter(key, filter, params) Then Return New List(Of ReportFact)
        Dim sql As String = "SELECT f.* FROM (" & ReportRules.FactsSql(st.Basis) & ") f WHERE " & filter & " ORDER BY f.fact_date, f.ref_no, f.line_id"
        Dim list As New List(Of ReportFact)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@from", st.StartDate)
                cmd.Parameters.AddWithValue("@to", st.ToExclusive)
                For Each p In params
                    cmd.Parameters.AddWithValue(p.Item1, p.Item2)
                Next
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(ReadFact(r))
                    End While
                End Using
            End Using
        End Using
        Return Signed(list, key)
    End Function

    ''' <summary>The facts behind a line from the statement's own snapshot (saved reports: shown as they were).</summary>
    Public Shared Function DrillDownFromSnapshot(st As IncomeStatement, key As String) As List(Of ReportFact)
        Dim parsed As LineFilter = ParseKey(key)
        If parsed Is Nothing Then Return New List(Of ReportFact)
        Dim rows = st.Facts.Where(Function(f) parsed.Matches(f)).
            OrderBy(Function(f) f.FactDate).ThenBy(Function(f) f.RefNo, StringComparer.Ordinal).ThenBy(Function(f) f.LineId).ToList()
        Return Signed(rows, key)
    End Function

    Private Shared Function Signed(rows As List(Of ReportFact), key As String) As List(Of ReportFact)
        If key <> KeyGrossProfit AndAlso key <> KeyNetIncome Then Return rows
        Return rows.Select(Function(f) If(f.Kind = ReportRules.KindRevenue, f, CopyWithAmount(f, -f.Amount))).ToList()
    End Function

    Private Shared Function CopyWithAmount(f As ReportFact, amount As Decimal) As ReportFact
        Return New ReportFact With {
            .FactDate = f.FactDate, .Kind = f.Kind, .AccountId = f.AccountId, .Amount = amount, .Source = f.Source,
            .SourceId = f.SourceId, .LineId = f.LineId, .RefNo = f.RefNo, .GroupName = f.GroupName,
            .Description = f.Description, .Party = f.Party}
    End Function

    ''' <summary>A parsed line key: which facts belong to the line.</summary>
    Private NotInheritable Class LineFilter
        Public Kinds As String()
        Public AccountId As Integer?
        Public Source As String
        Public Group As String

        Public Function Matches(f As ReportFact) As Boolean
            If Not Kinds.Contains(f.Kind) Then Return False
            If AccountId.HasValue AndAlso f.AccountId <> AccountId.Value Then Return False
            If Source IsNot Nothing AndAlso f.Source <> Source Then Return False
            If Group IsNot Nothing AndAlso Not String.Equals(f.GroupName, Group, StringComparison.OrdinalIgnoreCase) Then Return False
            Return True
        End Function
    End Class

    Private Shared Function ParseKey(key As String) As LineFilter
        If String.IsNullOrEmpty(key) Then Return Nothing
        Dim all As String() = {ReportRules.KindRevenue, ReportRules.KindCostOfServices, ReportRules.KindOperatingExpense}
        Select Case key
            Case KeyTotalRevenue : Return New LineFilter With {.Kinds = {ReportRules.KindRevenue}}
            Case KeyTotalCost : Return New LineFilter With {.Kinds = {ReportRules.KindCostOfServices}}
            Case KeyTotalOpex : Return New LineFilter With {.Kinds = {ReportRules.KindOperatingExpense}}
            Case KeyTotalExpenses : Return New LineFilter With {.Kinds = {ReportRules.KindCostOfServices, ReportRules.KindOperatingExpense}}
            Case KeyGrossProfit : Return New LineFilter With {.Kinds = {ReportRules.KindRevenue, ReportRules.KindCostOfServices}}
            Case KeyNetIncome : Return New LineFilter With {.Kinds = all}
        End Select
        Dim parts As String() = key.Split({":"c}, 4)
        If parts.Length < 2 Then Return Nothing
        Dim id As Integer
        If Not Integer.TryParse(parts(1), Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture, id) Then Return Nothing
        Dim kind As String
        Select Case parts(0)
            Case "REV" : kind = ReportRules.KindRevenue
            Case "COS" : kind = ReportRules.KindCostOfServices
            Case "OPX" : kind = ReportRules.KindOperatingExpense
            Case Else : Return Nothing
        End Select
        Dim f As New LineFilter With {.Kinds = {kind}, .AccountId = id}
        If parts.Length = 3 AndAlso parts(2) = "JE" Then
            f.Source = ReportRules.SourceJournal
        ElseIf parts.Length = 4 AndAlso parts(2) = "SVC" Then
            f.Source = ReportRules.SourceIncome
            f.Group = parts(3)
        ElseIf parts.Length <> 2 Then
            Return Nothing
        End If
        Return f
    End Function

    ''' <summary>The same filter as SQL over the facts (alias f); values go in as parameters.</summary>
    Private Shared Function TryLineFilter(key As String, ByRef sql As String, params As List(Of Tuple(Of String, Object))) As Boolean
        Dim f As LineFilter = ParseKey(key)
        If f Is Nothing Then Return False
        Dim parts As New List(Of String)
        Dim kindNames As New List(Of String)
        For i As Integer = 0 To f.Kinds.Length - 1
            kindNames.Add("@k" & i.ToString(Globalization.CultureInfo.InvariantCulture))
            params.Add(Tuple.Create(Of String, Object)(kindNames(i), f.Kinds(i)))
        Next
        parts.Add("f.kind IN (" & String.Join(", ", kindNames) & ")")
        If f.AccountId.HasValue Then
            parts.Add("f.account_id = @acc")
            params.Add(Tuple.Create(Of String, Object)("@acc", f.AccountId.Value))
        End If
        If f.Source IsNot Nothing Then
            parts.Add("f.source = @src")
            params.Add(Tuple.Create(Of String, Object)("@src", f.Source))
        End If
        If f.Group IsNot Nothing Then
            parts.Add("f.group_name = @grp")
            params.Add(Tuple.Create(Of String, Object)("@grp", f.Group))
        End If
        sql = String.Join(" AND ", parts)
        Return True
    End Function

#End Region

#Region "Excluded items and closed periods"

    ''' <summary>Pending transactions, likely duplicates and draft journal entries dated in the statement's period. Administrator only.</summary>
    Public Shared Function GetExcludedItems(st As IncomeStatement) As List(Of ExcludedItem)
        RequireAdmin()
        Using conn = Db.GetConnection()
            Return ReadExcluded(conn, st.Basis, st.StartDate, st.ToExclusive)
        End Using
    End Function

    Private Shared Function ReadExcluded(conn As MySqlConnection, method As AccountingMethod, fromDate As Date, toExclusive As Date) As List(Of ExcludedItem)
        Dim list As New List(Of ExcludedItem)
        Using cmd As New MySqlCommand(ReportRules.ExcludedItemsSql(method), conn)
            cmd.Parameters.AddWithValue("@from", fromDate.Date)
            cmd.Parameters.AddWithValue("@to", toExclusive.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New ExcludedItem With {
                        .Reason = Convert.ToString(r("reason")), .Source = Convert.ToString(r("source")),
                        .SourceId = Convert.ToInt32(r("source_id")), .RefNo = ColText(r, "ref_no"),
                        .ItemDate = Convert.ToDateTime(r("item_date")).Date, .Description = ColText(r, "description"),
                        .Party = ColText(r, "party"), .Amount = Convert.ToDecimal(r("amount"))})
                End While
            End Using
        End Using
        Return list
    End Function

    Private Shared Function Summarize(items As List(Of ExcludedItem)) As ExcludedSummary
        Return New ExcludedSummary With {
            .Unverified = items.Where(Function(i) i.Reason = RevenueRules.TextPending).Count(),
            .LikelyDuplicates = items.Where(Function(i) i.Reason = "Likely duplicate").Count(),
            .DraftJournals = items.Where(Function(i) i.Reason = "Draft journal entry").Count()}
    End Function

    ''' <summary>Names of the Closed accounting periods that overlap [first, last].</summary>
    Private Shared Function ReadClosedPeriods(conn As MySqlConnection, first As Date, last As Date) As List(Of String)
        Dim list As New List(Of String)
        Using cmd As New MySqlCommand("SELECT period_name FROM accounting_periods WHERE status = 'Closed' " &
                                      "AND start_date <= @last AND end_date >= @first ORDER BY start_date", conn)
            cmd.Parameters.AddWithValue("@first", first.Date)
            cmd.Parameters.AddWithValue("@last", last.Date)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(Convert.ToString(r("period_name")))
                End While
            End Using
        End Using
        Return list
    End Function

#End Region

#Region "Generate and report history"

    ''' <summary>
    ''' Computes the report (o.ReportType) and saves it to report_history (snapshot of every line and fact) with an
    ''' audit row, in one transaction. regeneratedFromId links "Regenerate with current data" to the old report.
    ''' Administrator only.
    ''' </summary>
    Public Shared Function Generate(o As StatementOptions, Optional regeneratedFromId As Integer? = Nothing) As IncomeStatement
        RequireAdmin()
        Dim st As IncomeStatement = BuildReport(o)
        Save(st, regeneratedFromId)
        Return st
    End Function

    Private Shared Sub Save(st As IncomeStatement, regeneratedFromId As Integer?)
        Dim json As String = ToJson(st)
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                st.ReportNo = IntegrationService.NextNumber(conn, tx, "RPT")
                Const sql As String =
                    "INSERT INTO report_history (report_no, report_type, period_type, start_date, end_date, accounting_method, requested_method, " &
                    "  total_revenue, cost_of_services, gross_profit, operating_expenses, net_income, excluded_items, closed_periods, " &
                    "  report_data, generated_by, generated_at, regenerated_from_id) " &
                    "VALUES (@no, @type, @period, @start, @end, @basis, @requested, @rev, @cos, @gp, @opx, @net, @excl, @closed, " &
                    "  @data, @by, @at, @from_id)"
                Using cmd As New MySqlCommand(sql, conn, tx)
                    cmd.Parameters.AddWithValue("@no", st.ReportNo)
                    cmd.Parameters.AddWithValue("@type", st.ReportType)
                    cmd.Parameters.AddWithValue("@period", st.PeriodType.ToString())
                    cmd.Parameters.AddWithValue("@start", st.StartDate)
                    cmd.Parameters.AddWithValue("@end", st.EndDate)
                    cmd.Parameters.AddWithValue("@basis", st.Basis.ToString())
                    cmd.Parameters.AddWithValue("@requested", st.RequestedBasis.ToString())
                    cmd.Parameters.AddWithValue("@rev", st.TotalRevenue)
                    cmd.Parameters.AddWithValue("@cos", st.CostOfServices)
                    cmd.Parameters.AddWithValue("@gp", st.GrossProfit)
                    cmd.Parameters.AddWithValue("@opx", st.OperatingExpenses)
                    cmd.Parameters.AddWithValue("@net", st.NetIncome)
                    cmd.Parameters.AddWithValue("@excl", st.Excluded.Total)
                    cmd.Parameters.AddWithValue("@closed", If(st.ClosedPeriods.Count = 0, DBNull.Value, CObj(Truncate(String.Join(", ", st.ClosedPeriods), 255))))
                    cmd.Parameters.AddWithValue("@data", json)
                    cmd.Parameters.AddWithValue("@by", Session.CurrentUser.Id)
                    cmd.Parameters.AddWithValue("@at", st.GeneratedAt)
                    cmd.Parameters.AddWithValue("@from_id", If(regeneratedFromId.HasValue, CObj(regeneratedFromId.Value), DBNull.Value))
                    cmd.ExecuteNonQuery()
                    st.HistoryId = CInt(cmd.LastInsertedId)
                End Using
                If regeneratedFromId.HasValue Then
                    Using cmd As New MySqlCommand("SELECT report_no FROM report_history WHERE id = @id", conn, tx)
                        cmd.Parameters.AddWithValue("@id", regeneratedFromId.Value)
                        st.RegeneratedFromNo = Convert.ToString(cmd.ExecuteScalar())
                    End Using
                End If
                AuditService.Log(conn, tx, AuditService.Actions.Generate, HistoryTable, st.HistoryId, Nothing,
                                 AuditService.Values("report_no", st.ReportNo, "report_type", st.ReportType, "period_type", st.PeriodType.ToString(),
                                                     "start_date", st.StartDate.ToString("yyyy-MM-dd"), "end_date", st.EndDate.ToString("yyyy-MM-dd"),
                                                     "basis", st.Basis.ToString(), "total_revenue", st.TotalRevenue, "cost_of_services", st.CostOfServices,
                                                     "gross_profit", st.GrossProfit, "operating_expenses", st.OperatingExpenses, "net_income", st.NetIncome,
                                                     "excluded_items", st.Excluded.Total, "regenerated_from", If(st.RegeneratedFromNo, "")),
                                 $"Generated {st.ReportType} {st.ReportNo} for {st.PeriodLabel} ({st.BasisText})" &
                                 If(st.RegeneratedFromNo.Length > 0, ", regenerated from " & st.RegeneratedFromNo, ""))
                tx.Commit()
            End Using
        End Using
    End Sub

    Private Shared Function Truncate(s As String, max As Integer) As String
        Return If(s.Length <= max, s, s.Substring(0, max - 1) & "…")
    End Function

    Private Const HistorySelect As String =
        "SELECT h.id, h.report_no, h.report_type, h.period_type, h.start_date, h.end_date, h.accounting_method, h.total_revenue, " &
        "       h.net_income, h.excluded_items, h.closed_periods, h.generated_at, COALESCE(u.full_name, u.username, '') AS generated_by, " &
        "       COALESCE(p.report_no, '') AS regenerated_from_no " &
        "FROM report_history h LEFT JOIN users u ON u.id = h.generated_by LEFT JOIN report_history p ON p.id = h.regenerated_from_id "

    ''' <summary>
    ''' Saved reports, newest first (at most 500). search matches the report no., period type, the user's name or
    ''' username, the month name ("December", "Dec 2026") or a date (yyyy-MM-dd) inside the range. Administrator only.
    ''' </summary>
    Public Shared Function ListHistory(search As String) As List(Of ReportHistoryItem)
        RequireAdmin()
        Dim q As String = If(search, "").Trim()
        Dim where As String = ""
        Dim exactDate As Date
        Dim hasDate As Boolean = Date.TryParseExact(q, "yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.None, exactDate)
        If q.Length > 0 Then
            where = "WHERE (h.report_no LIKE @q OR h.period_type LIKE @q OR h.report_type LIKE @q OR u.full_name LIKE @q OR u.username LIKE @q " &
                    "   OR DATE_FORMAT(h.start_date, '%M %Y') LIKE @q OR DATE_FORMAT(h.start_date, '%b %Y') LIKE @q " &
                    "   OR DATE_FORMAT(h.end_date, '%M %Y') LIKE @q" & If(hasDate, " OR @d BETWEEN h.start_date AND h.end_date", "") & ") "
        End If
        Dim list As New List(Of ReportHistoryItem)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(HistorySelect & where & "ORDER BY h.generated_at DESC, h.id DESC LIMIT @limit", conn)
                If q.Length > 0 Then cmd.Parameters.AddWithValue("@q", "%" & EscapeLike(q) & "%")
                If hasDate Then cmd.Parameters.AddWithValue("@d", exactDate)
                cmd.Parameters.AddWithValue("@limit", HistoryLimit)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(New ReportHistoryItem With {
                            .Id = Convert.ToInt32(r("id")), .ReportNo = Convert.ToString(r("report_no")),
                            .ReportType = Convert.ToString(r("report_type")), .PeriodType = Convert.ToString(r("period_type")),
                            .StartDate = Convert.ToDateTime(r("start_date")).Date, .EndDate = Convert.ToDateTime(r("end_date")).Date,
                            .Basis = Convert.ToString(r("accounting_method")), .TotalRevenue = Convert.ToDecimal(r("total_revenue")),
                            .NetIncome = Convert.ToDecimal(r("net_income")), .ExcludedItems = Convert.ToInt32(r("excluded_items")),
                            .ClosedPeriods = ColText(r, "closed_periods"), .GeneratedAt = Convert.ToDateTime(r("generated_at")),
                            .GeneratedBy = Convert.ToString(r("generated_by")), .RegeneratedFromNo = Convert.ToString(r("regenerated_from_no"))})
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

    Private Shared Function EscapeLike(text As String) As String
        Return text.Replace("\", "\\").Replace("%", "\%").Replace("_", "\_")
    End Function

    ''' <summary>
    ''' A saved report exactly as it was saved (from its JSON snapshot, never recomputed), with an audit "View" row.
    ''' Administrator only.
    ''' </summary>
    Public Shared Function OpenHistory(id As Integer) As IncomeStatement
        RequireAdmin()
        Dim st As IncomeStatement = Nothing
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand("SELECT h.report_no, h.report_data, COALESCE(p.report_no, '') AS regenerated_from_no " &
                                          "FROM report_history h LEFT JOIN report_history p ON p.id = h.regenerated_from_id WHERE h.id = @id", conn)
                cmd.Parameters.AddWithValue("@id", id)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Throw New ActionRefusedException("That saved report no longer exists.")
                    Dim data As String = ColText(r, "report_data")
                    If data.Length = 0 Then Throw New ActionRefusedException("That saved report has no snapshot and can't be shown.")
                    st = FromJson(data)
                    st.HistoryId = id
                    st.ReportNo = Convert.ToString(r("report_no"))
                    st.RegeneratedFromNo = Convert.ToString(r("regenerated_from_no"))
                    st.FromHistory = True
                End Using
            End Using
            AuditService.Log(conn, Nothing, AuditService.Actions.View, HistoryTable, id, Nothing, Nothing,
                             $"Opened saved report {st.ReportNo} ({st.ReportType}, {st.PeriodLabel}) from Report History")
        End Using
        Return st
    End Function

    ''' <summary>JSON settings for the snapshot: dates as plain ISO text (no time-zone shifts).</summary>
    Public Shared Function SnapshotSettings() As DataContractJsonSerializerSettings
        Return New DataContractJsonSerializerSettings With {.DateTimeFormat = New DateTimeFormat("yyyy-MM-dd'T'HH:mm:ss", Globalization.CultureInfo.InvariantCulture)}
    End Function

    Public Shared Function ToJson(st As IncomeStatement) As String
        Dim ser As New DataContractJsonSerializer(GetType(IncomeStatement), SnapshotSettings())
        Using ms As New MemoryStream()
            ser.WriteObject(ms, st)
            Return Encoding.UTF8.GetString(ms.ToArray())
        End Using
    End Function

    Public Shared Function FromJson(json As String) As IncomeStatement
        Dim ser As New DataContractJsonSerializer(GetType(IncomeStatement), SnapshotSettings())
        Using ms As New MemoryStream(Encoding.UTF8.GetBytes(json))
            Dim st As IncomeStatement = CType(ser.ReadObject(ms), IncomeStatement)
            ' DataContract skips constructors and initializers: make sure nothing is Nothing.
            If st.Lines Is Nothing Then st.Lines = New List(Of StatementLine)
            If st.Facts Is Nothing Then st.Facts = New List(Of ReportFact)
            If st.Excluded Is Nothing Then st.Excluded = New ExcludedSummary()
            If st.ClosedPeriods Is Nothing Then st.ClosedPeriods = New List(Of String)
            If st.ReportType Is Nothing Then st.ReportType = IncomeStatement.ReportTypeName
            If st.GeneratedBy Is Nothing Then st.GeneratedBy = ""
            If st.PeriodLabel Is Nothing Then st.PeriodLabel = ""
            st.ReportNo = ""
            st.RegeneratedFromNo = ""
            Return st
        End Using
    End Function

#End Region

End Class
