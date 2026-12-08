Imports System.Globalization
Imports MySql.Data.MySqlClient

''' <summary>
''' Revenue and expense categories (Settings > Accounting). Categories are data, not code: each one has its own
''' ledger account (revenue 4xxx, cost of services 5xxx, operating expense 6xxx), which is what the Income
''' Statement groups by. Adding a category creates that account; deactivating hides the category from new
''' records but keeps its history in the reports. Administrators only, every change audited.
''' At least one active revenue category, and active expense categories for both Operating and Inventory,
''' always remain (imports and Add Operating Expense need them).
''' </summary>
Public NotInheritable Class CategoryRepository

    Private Sub New()
    End Sub

    Public Shared Function List(kind As CategoryKind) As List(Of CategoryRow)
        SettingsGuard.RequireAdminNow("view the categories")
        Dim sql As String
        If kind = CategoryKind.Revenue Then
            sql = "SELECT c.id, c.name, COALESCE(c.description, '') AS description, 'Both' AS applies_to, 0 AS can_capitalise, c.is_active, c.sort_order, " &
                  "       la.id AS account_id, la.code, la.name AS account_name, la.account_type, " &
                  "       (SELECT COUNT(*) FROM revenue_transactions t WHERE t.revenue_category_id = c.id AND t.is_deleted = 0) AS usage_count " &
                  "FROM revenue_categories c JOIN ledger_accounts la ON la.id = c.account_id ORDER BY c.is_active DESC, c.sort_order, c.name"
        Else
            sql = "SELECT c.id, c.name, COALESCE(c.description, '') AS description, c.applies_to, c.can_capitalise, c.is_active, c.sort_order, " &
                  "       la.id AS account_id, la.code, la.name AS account_name, la.account_type, " &
                  "       (SELECT COUNT(*) FROM expense_transactions t WHERE t.expense_category_id = c.id AND t.is_deleted = 0) AS usage_count " &
                  "FROM expense_categories c JOIN ledger_accounts la ON la.id = c.account_id ORDER BY c.is_active DESC, c.sort_order, c.name"
        End If
        Dim rows As New List(Of CategoryRow)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        rows.Add(New CategoryRow With {
                            .Kind = kind,
                            .Id = Convert.ToInt32(r("id")),
                            .Name = Convert.ToString(r("name")),
                            .Description = Convert.ToString(r("description")),
                            .AppliesTo = Convert.ToString(r("applies_to")),
                            .CanCapitalise = Convert.ToInt32(r("can_capitalise")) <> 0,
                            .IsActive = Convert.ToBoolean(r("is_active")),
                            .SortOrder = Convert.ToInt32(r("sort_order")),
                            .AccountId = Convert.ToInt32(r("account_id")),
                            .AccountCode = Convert.ToString(r("code")),
                            .AccountName = Convert.ToString(r("account_name")),
                            .AccountType = Convert.ToString(r("account_type")),
                            .UsageCount = Convert.ToInt32(r("usage_count"))})
                    End While
                End Using
            End Using
        End Using
        Return rows
    End Function

    ''' <summary>Adds a category and its ledger account. Returns the new category id.</summary>
    Public Shared Function Add(c As CategoryRow) As Integer
        SettingsGuard.RequireAdmin("add categories")
        If c.Kind = CategoryKind.Revenue Then c.AccountType = LedgerTypes.Revenue
        Fail(SettingsRules.CategoryProblem(c))
        Dim name As String = c.Name.Trim()
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                RequireUniqueName(conn, tx, c.Table, name, 0)

                Dim code As String = NextCode(conn, tx, c.AccountType)
                Dim accountName As String = FreeAccountName(conn, tx, name, c.AccountType)
                Dim accountId As Integer
                Using cmd As New MySqlCommand(
                    "INSERT INTO ledger_accounts (code, name, account_type, description, is_system, sort_order) " &
                    "VALUES (@c, @n, @t, @d, 0, @so); SELECT LAST_INSERT_ID();", conn, tx)
                    cmd.Parameters.AddWithValue("@c", code)
                    cmd.Parameters.AddWithValue("@n", accountName)
                    cmd.Parameters.AddWithValue("@t", c.AccountType)
                    cmd.Parameters.AddWithValue("@d", $"Category: {name}")
                    cmd.Parameters.AddWithValue("@so", Integer.Parse(code, CultureInfo.InvariantCulture))
                    accountId = Convert.ToInt32(cmd.ExecuteScalar())
                End Using

                Dim sortOrder As Integer
                Using cmd As New MySqlCommand($"SELECT COALESCE(MAX(sort_order), 0) + 1 FROM {c.Table}", conn, tx)
                    sortOrder = Convert.ToInt32(cmd.ExecuteScalar())
                End Using
                Dim id As Integer
                Dim sql As String = If(c.Kind = CategoryKind.Revenue,
                    "INSERT INTO revenue_categories (name, description, account_id, is_active, sort_order) VALUES (@n, @d, @a, 1, @so); SELECT LAST_INSERT_ID();",
                    "INSERT INTO expense_categories (name, description, applies_to, account_id, can_capitalise, is_active, sort_order) " &
                    "VALUES (@n, @d, @ap, @a, @cap, 1, @so); SELECT LAST_INSERT_ID();")
                Using cmd As New MySqlCommand(sql, conn, tx)
                    cmd.Parameters.AddWithValue("@n", name)
                    cmd.Parameters.AddWithValue("@d", NullIfEmpty(c.Description))
                    cmd.Parameters.AddWithValue("@a", accountId)
                    cmd.Parameters.AddWithValue("@so", sortOrder)
                    cmd.Parameters.AddWithValue("@ap", c.AppliesTo)
                    cmd.Parameters.AddWithValue("@cap", c.CanCapitalise)
                    id = Convert.ToInt32(cmd.ExecuteScalar())
                End Using
                Dim values = AuditService.Values("name", name, "description", NullIfEmpty(c.Description), "account", $"{code} {accountName}", "report_group", c.AccountType)
                If c.Kind = CategoryKind.Expense Then
                    values("applies_to") = c.AppliesTo
                    values("can_capitalise") = c.CanCapitalise
                End If
                AuditService.Log(conn, tx, AuditService.Actions.Add, c.Table, id, Nothing, values,
                                 $"{KindText(c.Kind)} category {name} added with ledger account {code}.")
                AuditService.Log(conn, tx, AuditService.Actions.Add, "ledger_accounts", accountId, Nothing,
                                 AuditService.Values("code", code, "name", accountName, "account_type", c.AccountType),
                                 $"Ledger account {code} {accountName} created for the {name} category.")
                tx.Commit()
                Return id
            End Using
        End Using
    End Function

    ''' <summary>Edits name, description (and for expenses where it applies and capitalisation). The report group stays.</summary>
    Public Shared Sub Update(c As CategoryRow)
        SettingsGuard.RequireAdmin("edit categories")
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                Dim old As CategoryRow = Lock(conn, tx, c.Kind, c.Id)
                c.AccountType = old.AccountType
                Fail(SettingsRules.CategoryProblem(c))
                Dim name As String = c.Name.Trim()
                RequireUniqueName(conn, tx, c.Table, name, c.Id)
                If c.Kind = CategoryKind.Expense AndAlso old.IsActive Then
                    RequireCoverage(conn, tx, c.Id, c.AppliesTo)
                End If

                Dim oldV As New Dictionary(Of String, Object), newV As New Dictionary(Of String, Object)
                Dim diff = Sub(key As String, o As Object, n As Object)
                               If Not Equals(o, n) Then
                                   oldV(key) = o
                                   newV(key) = n
                               End If
                           End Sub
                diff("name", old.Name, name)
                diff("description", NullIfEmpty(old.Description), NullIfEmpty(c.Description))
                If c.Kind = CategoryKind.Expense Then
                    diff("applies_to", old.AppliesTo, c.AppliesTo)
                    diff("can_capitalise", old.CanCapitalise, c.CanCapitalise)
                End If
                If newV.Count = 0 Then
                    tx.Commit()
                    Return
                End If
                Dim sql As String = If(c.Kind = CategoryKind.Revenue,
                    "UPDATE revenue_categories SET name = @n, description = @d WHERE id = @id",
                    "UPDATE expense_categories SET name = @n, description = @d, applies_to = @ap, can_capitalise = @cap WHERE id = @id")
                Using cmd As New MySqlCommand(sql, conn, tx)
                    cmd.Parameters.AddWithValue("@n", name)
                    cmd.Parameters.AddWithValue("@d", NullIfEmpty(c.Description))
                    cmd.Parameters.AddWithValue("@ap", c.AppliesTo)
                    cmd.Parameters.AddWithValue("@cap", c.CanCapitalise)
                    cmd.Parameters.AddWithValue("@id", c.Id)
                    cmd.ExecuteNonQuery()
                End Using
                ' A category's own (non-system) ledger account follows its name, so the reports show the new name.
                If old.Name <> name Then
                    Using cmd As New MySqlCommand("SELECT COUNT(*) FROM ledger_accounts WHERE name = @n AND id <> @a", conn, tx)
                        cmd.Parameters.AddWithValue("@n", name)
                        cmd.Parameters.AddWithValue("@a", old.AccountId)
                        If Convert.ToInt32(cmd.ExecuteScalar()) = 0 Then
                            Using upd As New MySqlCommand("UPDATE ledger_accounts SET name = @n WHERE id = @a AND is_system = 0", conn, tx)
                                upd.Parameters.AddWithValue("@n", name)
                                upd.Parameters.AddWithValue("@a", old.AccountId)
                                upd.ExecuteNonQuery()
                            End Using
                        End If
                    End Using
                End If
                AuditService.Log(conn, tx, AuditService.Actions.Edit, c.Table, c.Id, oldV, newV, $"{KindText(c.Kind)} category {name} edited.")
                tx.Commit()
            End Using
        End Using
    End Sub

    ''' <summary>Activates or deactivates a category. Deactivated categories stay in past records and reports.</summary>
    Public Shared Sub SetActive(kind As CategoryKind, id As Integer, active As Boolean)
        SettingsGuard.RequireAdmin(If(active, "activate", "deactivate") & " categories")
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                Dim old As CategoryRow = Lock(conn, tx, kind, id)
                If old.IsActive = active Then
                    tx.Commit()
                    Return
                End If
                If Not active Then
                    If kind = CategoryKind.Revenue Then
                        Using cmd As New MySqlCommand("SELECT COUNT(*) FROM revenue_categories WHERE is_active = 1 AND id <> @id", conn, tx)
                            cmd.Parameters.AddWithValue("@id", id)
                            If Convert.ToInt32(cmd.ExecuteScalar()) = 0 Then
                                Throw New SettingsActionException($"{old.Name} is the only active revenue category. Add or activate another one first.")
                            End If
                        End Using
                    Else
                        RequireCoverage(conn, tx, id, Nothing)
                    End If
                End If
                Using cmd As New MySqlCommand($"UPDATE {old.Table} SET is_active = @a WHERE id = @id", conn, tx)
                    cmd.Parameters.AddWithValue("@a", active)
                    cmd.Parameters.AddWithValue("@id", id)
                    cmd.ExecuteNonQuery()
                End Using
                AuditService.Log(conn, tx, If(active, AuditService.Actions.Activate, AuditService.Actions.Deactivate), old.Table, id,
                                 AuditService.Values("is_active", Not active), AuditService.Values("is_active", active),
                                 $"{KindText(kind)} category {old.Name} {If(active, "activated", "deactivated")}.")
                tx.Commit()
            End Using
        End Using
    End Sub

#Region "Helpers"

    Private Shared Function KindText(kind As CategoryKind) As String
        Return If(kind = CategoryKind.Revenue, "Revenue", "Expense")
    End Function

    Private Shared Sub Fail(problem As String)
        If problem IsNot Nothing Then Throw New SettingsActionException(problem)
    End Sub

    Private Shared Function NullIfEmpty(text As String) As Object
        Dim t As String = If(text, "").Trim()
        Return If(t.Length = 0, Nothing, t)
    End Function

    Private Shared Function Lock(conn As MySqlConnection, tx As MySqlTransaction, kind As CategoryKind, id As Integer) As CategoryRow
        Dim table As String = If(kind = CategoryKind.Revenue, "revenue_categories", "expense_categories")
        Dim cols As String = If(kind = CategoryKind.Revenue, "'Both' AS applies_to, 0 AS can_capitalise", "c.applies_to, c.can_capitalise")
        Using cmd As New MySqlCommand(
            $"SELECT c.id, c.name, COALESCE(c.description, '') AS description, {cols}, c.is_active, c.account_id, la.account_type " &
            $"FROM {table} c JOIN ledger_accounts la ON la.id = c.account_id WHERE c.id = @id FOR UPDATE", conn, tx)
            cmd.Parameters.AddWithValue("@id", id)
            Using r = cmd.ExecuteReader()
                If Not r.Read() Then Throw New SettingsActionException("That category no longer exists.")
                Return New CategoryRow With {
                    .Kind = kind, .Id = id, .Name = Convert.ToString(r("name")), .Description = Convert.ToString(r("description")),
                    .AppliesTo = Convert.ToString(r("applies_to")), .CanCapitalise = Convert.ToInt32(r("can_capitalise")) <> 0,
                    .IsActive = Convert.ToBoolean(r("is_active")), .AccountId = Convert.ToInt32(r("account_id")),
                    .AccountType = Convert.ToString(r("account_type"))}
            End Using
        End Using
    End Function

    Private Shared Sub RequireUniqueName(conn As MySqlConnection, tx As MySqlTransaction, table As String, name As String, exceptId As Integer)
        Using cmd As New MySqlCommand($"SELECT COUNT(*) FROM {table} WHERE name = @n AND id <> @id", conn, tx)
            cmd.Parameters.AddWithValue("@n", name)
            cmd.Parameters.AddWithValue("@id", exceptId)
            If Convert.ToInt32(cmd.ExecuteScalar()) > 0 Then Throw New SettingsActionException($"A category named ""{name}"" already exists.")
        End Using
    End Sub

    ''' <summary>
    ''' After changing expense category id (deactivating it: newAppliesTo = Nothing; or changing where it applies), active
    ''' categories must still cover Operating expenses and Inventory purchases.
    ''' </summary>
    Private Shared Sub RequireCoverage(conn As MySqlConnection, tx As MySqlTransaction, id As Integer, newAppliesTo As String)
        For Each need In {"Operating", "Inventory"}
            If newAppliesTo IsNot Nothing AndAlso (newAppliesTo = need OrElse newAppliesTo = "Both") Then Continue For
            Using cmd As New MySqlCommand("SELECT COUNT(*) FROM expense_categories WHERE is_active = 1 AND id <> @id AND applies_to IN (@n, 'Both')", conn, tx)
                cmd.Parameters.AddWithValue("@id", id)
                cmd.Parameters.AddWithValue("@n", need)
                If Convert.ToInt32(cmd.ExecuteScalar()) = 0 Then
                    Dim what As String = If(need = "Operating", "operating expenses (Add Operating Expense)", "Inventory purchases (imports)")
                    Throw New SettingsActionException($"No other active expense category is left for {what}. Add or activate one first.")
                End If
            End Using
        Next
    End Sub

    ''' <summary>Next free code in the type's range: revenue 4000–4999, cost of services 5000–5999, operating expense 6000–6999 (steps of 10 when possible).</summary>
    Private Shared Function NextCode(conn As MySqlConnection, tx As MySqlTransaction, accountType As String) As String
        Dim first As Integer = If(accountType = LedgerTypes.Revenue, 4000, If(accountType = LedgerTypes.CostOfServices, 5000, 6000))
        Dim last As Integer = first + 999
        Dim used As New HashSet(Of Integer)
        Using cmd As New MySqlCommand("SELECT code FROM ledger_accounts", conn, tx)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    Dim n As Integer
                    If Integer.TryParse(Convert.ToString(r(0)), NumberStyles.None, CultureInfo.InvariantCulture, n) Then used.Add(n)
                End While
            End Using
        End Using
        Dim highest As Integer = used.Where(Function(n) n >= first AndAlso n <= last).DefaultIfEmpty(first - 10).Max()
        Dim candidate As Integer = (highest \ 10) * 10 + 10
        While candidate <= last
            If Not used.Contains(candidate) Then Return candidate.ToString(CultureInfo.InvariantCulture)
            candidate += 10
        End While
        For n As Integer = first To last
            If Not used.Contains(n) Then Return n.ToString(CultureInfo.InvariantCulture)
        Next
        Throw New SettingsActionException("There are no free account codes left in this group.")
    End Function

    ''' <summary>The category name, or "Name (Revenue)" / "Name (Expense)" when a ledger account already has that name.</summary>
    Private Shared Function FreeAccountName(conn As MySqlConnection, tx As MySqlTransaction, name As String, accountType As String) As String
        For Each candidate In {name, $"{name} ({If(accountType = LedgerTypes.Revenue, "Revenue", "Expense")})"}
            Using cmd As New MySqlCommand("SELECT COUNT(*) FROM ledger_accounts WHERE name = @n", conn, tx)
                cmd.Parameters.AddWithValue("@n", candidate)
                If Convert.ToInt32(cmd.ExecuteScalar()) = 0 AndAlso candidate.Length <= 100 Then Return candidate
            End Using
        Next
        Throw New SettingsActionException($"A ledger account named ""{name}"" already exists. Choose another category name.")
    End Function

#End Region

End Class
