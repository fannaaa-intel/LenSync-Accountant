Imports MySql.Data.MySqlClient

''' <summary>
''' The ONLY code that reads the other systems (CLAUDE.md › Data sources). Until the real Billing System
''' is connected, it reads the local staging table billing_payments (filled by seed.sql). Connecting the
''' real system means rewriting ReadBillingPayments only; the import below stays the same.
'''
''' Refresh from Billing imports every billing transaction that is not in LenSync yet:
'''   * skips rows already imported (same source_system + source_ref; the unique key backs this up when
'''     two PCs refresh at once), so a second Refresh imports nothing;
'''   * skips rows dated inside a closed accounting period (the database would refuse them anyway);
'''   * creates missing customers, and matches service, package and payment method by name;
'''   * flags likely duplicates: same invoice, amount and payment date as an earlier row, different source ref;
'''   * stores empty package / reference / method values as NULL;
'''   * each row and its audit_log "Import" row commit together; one summary audit row per Refresh.
'''   * credit terms: the ones Billing sends (credit_terms_days, see ReadBillingPayments); without them, the ones the
'''     invoice already has here, else Settings > General > Default credit terms. Due date = invoice date + terms.
''' New rows start pending: they reach the totals only after the administrator approves them.
'''
''' Refresh from Inventory (Phase 5) works the same way on inventory_purchases → expense_transactions
''' (source 'Inventory'): skips known source refs, skips closed periods, creates missing suppliers, matches
''' A purchase keeps the due date Inventory sends, and its terms are the days up to it; without one it has no terms.
''' category and payment method by name (unknown category → "Other Operating Expenses"), and flags likely
''' duplicates: same supplier, total amount and purchase date as an earlier purchase, different source ref.
''' GetInventoryPurchase reads one purchase back for "View purchase record".
''' Call off the UI thread.
''' </summary>
Public NotInheritable Class IntegrationService

    Private Sub New()
    End Sub

    Public Const BillingSystem As String = "Billing"
    Public Const InventorySystem As String = "Inventory"
    Private Const RevenueTable As String = "revenue_transactions"
    Private Const ExpenseTable As String = "expense_transactions"
    Private Const FallbackCategory As String = "Other Income"
    Private Const FallbackExpenseCategory As String = "Other Operating Expenses"

    Public Shared Function RefreshFromBilling() As BillingImportResult
        If Not Session.IsLoggedIn Then Throw New InvalidOperationException("Log in before refreshing from Billing.")
        Dim result As New BillingImportResult()
        Using conn = Db.GetConnection()
            Dim source As List(Of BillingPayment) = ReadBillingPayments(conn)
            Dim known As HashSet(Of String) = ImportedSourceRefs(conn)
            Dim lookups As Lookups = Lookups.Load(conn)
            For Each p In source
                If known.Contains(p.SourceRef) Then
                    result.Skipped += 1
                Else
                    ImportOne(conn, p, lookups, result)
                    known.Add(p.SourceRef)
                End If
            Next
            ' Auto-sync runs every 30 seconds: only log a summary when the run did something (each imported row
            ' already has its own audit entry), so the activity log isn't flooded with "0 imported" lines.
            If result.Imported + result.Flagged + result.Failed + result.ClosedPeriod > 0 Then AuditService.Log(conn, Nothing, AuditService.Actions.Import, RevenueTable, Nothing, Nothing,
                             AuditService.Values("source", BillingSystem, "imported", result.Imported, "skipped", result.Skipped,
                                                 "flagged", result.Flagged, "closed_period", result.ClosedPeriod,
                                                 "failed", result.Failed, "new_customers", result.NewCustomers),
                             "Refresh from Billing: " & result.Summary)
        End Using
        AppLog.Info("Refresh from Billing: " & result.Summary &
                    If(result.ImportedNumbers.Count > 0, " (" & String.Join(", ", result.ImportedNumbers) & ")", ""))
        For Each e In result.Errors
            AppLog.Warn("Billing import: " & e)
        Next
        Return result
    End Function

#Region "Source (the part to replace when the real Billing System is connected)"

    ''' <summary>
    ''' EXPECTED FROM BILLING: the field that carries an invoice's credit terms. A whole number of days counted from
    ''' invoice_date, 0 to 365: 30 = n/30, 0 = due on receipt. Every payment of an invoice carries the same number.
    ''' NULL, a missing field or a number outside that range = Billing sent no terms, and LenSync uses its own.
    ''' If the real Billing System names it differently, change only this constant.
    ''' </summary>
    Private Const BillingTermsField As String = "credit_terms_days"

    ''' <summary>Every transaction the Billing System has recorded, oldest first. SELECT *: the terms field is optional.</summary>
    Private Shared Function ReadBillingPayments(conn As MySqlConnection) As List(Of BillingPayment)
        Const sql As String =
            "SELECT * FROM billing_payments ORDER BY recorded_at, id"
        Dim list As New List(Of BillingPayment)
        Using cmd As New MySqlCommand(sql, conn)
            Using r = cmd.ExecuteReader()
                Dim termsAt As Integer = Enumerable.Range(0, r.FieldCount).
                    Where(Function(i) String.Equals(r.GetName(i), BillingTermsField, StringComparison.OrdinalIgnoreCase)).DefaultIfEmpty(-1).First()
                While r.Read()
                    list.Add(New BillingPayment With {
                        .StagingId = Convert.ToInt32(r("id")),
                        .SourceRef = Text(r("source_ref")),
                        .InvoiceNo = Text(r("invoice_no")),
                        .InvoiceDate = Convert.ToDateTime(r("invoice_date")).Date,
                        .CustomerName = Text(r("customer_name")),
                        .CustomerContact = Text(r("customer_contact")),
                        .CustomerEmail = Text(r("customer_email")),
                        .ServiceName = Text(r("service_name")),
                        .PackageName = Text(r("package_name")),
                        .InvoiceTotal = Convert.ToDecimal(r("invoice_total")),
                        .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                        .BalanceAfter = Convert.ToDecimal(r("balance_after")),
                        .PaymentDate = If(IsDBNull(r("payment_date")), CType(Nothing, Date?), Convert.ToDateTime(r("payment_date")).Date),
                        .PaymentMethod = Text(r("payment_method")),
                        .ReferenceNo = Text(r("reference_no")),
                        .PaymentStatus = Text(r("payment_status")),
                        .CreditTermsDays = BillingTerms(If(termsAt < 0, Nothing, r(termsAt))),
                        .RecordedAt = Convert.ToDateTime(r("recorded_at"))})
                End While
            End Using
        End Using
        Return list
    End Function

    ''' <summary>The terms Billing sent, or Nothing when there are none or they aren't 0 to 365 whole days.</summary>
    Private Shared Function BillingTerms(value As Object) As Integer?
        Dim days As Integer? = Nothing
        Return If(CreditTerms.TryParse(Text(value), days), days, Nothing)
    End Function

    ''' <summary>Trimmed text; NULL becomes "".</summary>
    Private Shared Function Text(value As Object) As String
        Return If(IsDBNull(value) OrElse value Is Nothing, "", Convert.ToString(value).Trim())
    End Function

#End Region

#Region "Import"

    Private Shared Function ImportedSourceRefs(conn As MySqlConnection) As HashSet(Of String)
        ' source_ref compares case-insensitively in the database (utf8mb4_unicode_ci), so here too.
        Dim refs As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Using cmd As New MySqlCommand("SELECT source_ref FROM revenue_transactions WHERE source_system = @s", conn)
            cmd.Parameters.AddWithValue("@s", BillingSystem)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    refs.Add(Convert.ToString(r(0)))
                End While
            End Using
        End Using
        Return refs
    End Function

    Private Shared Sub ImportOne(conn As MySqlConnection, p As BillingPayment, lookups As Lookups, result As BillingImportResult)
        Dim factDate As Date = If(p.PaymentDate, p.InvoiceDate)
        Try
            Using tx = conn.BeginTransaction()
                If PeriodIsClosed(conn, tx, factDate) Then
                    result.ClosedPeriod += 1
                    result.Errors.Add($"{p.SourceRef} ({p.InvoiceNo}) is dated {factDate:yyyy-MM-dd}, inside a closed accounting period: not imported.")
                    Return   ' Dispose rolls back (nothing written)
                End If

                Dim newCustomer As Boolean
                Dim customerId As Integer = FindOrCreateCustomer(conn, tx, p, newCustomer)
                Dim service As LookupItem = lookups.Service(p.ServiceName)
                Dim package As LookupItem = lookups.Package(p.PackageName)
                Dim methodId As Integer? = lookups.Method(p.PaymentMethod)
                Dim categoryId As Integer = If(package?.CategoryId, If(service?.CategoryId, lookups.FallbackCategoryId))
                Dim dup As Tuple(Of Integer, String) = FindLikelyDuplicate(conn, tx, p)
                Dim terms As Integer = If(p.CreditTermsDays, If(InvoiceTerms(conn, tx, p.InvoiceNo), lookups.DefaultTermsDays))
                Dim due As Date = CreditTerms.DueDate(p.InvoiceDate, terms)
                Dim no As String = NextNumber(conn, tx, "REV")
                Dim dupNote As String = If(dup Is Nothing, Nothing, "Same invoice, amount and payment date as " & dup.Item2)

                Const insertSql As String =
                    "INSERT INTO revenue_transactions " &
                    " (transaction_no, source_system, source_ref, billing_payment_id, invoice_no, invoice_date, credit_terms_days, due_date, customer_id, customer_name, " &
                    "  service_id, package_id, service_name, package_name, revenue_category_id, invoice_total, amount_paid, balance_after, " &
                    "  payment_date, payment_method_id, reference_no, payment_status, is_verified, is_duplicate, duplicate_of_id, duplicate_note, " &
                    "  imported_by, imported_at) " &
                    "VALUES (@no, @src, @ref, @bpid, @inv, @invdate, @terms, @due, @cust, @custname, @svc, @pkg, @svcname, @pkgname, @cat, @total, @paid, " &
                    "        @bal, @paydate, @pm, @refno, @status, 0, @dup, @dupof, @dupnote, @by, NOW())"
                Dim newId As Long
                Using cmd As New MySqlCommand(insertSql, conn, tx)
                    cmd.Parameters.AddWithValue("@no", no)
                    cmd.Parameters.AddWithValue("@src", BillingSystem)
                    cmd.Parameters.AddWithValue("@ref", p.SourceRef)
                    cmd.Parameters.AddWithValue("@bpid", DbValue(p.StagingId))
                    cmd.Parameters.AddWithValue("@inv", p.InvoiceNo)
                    cmd.Parameters.AddWithValue("@invdate", p.InvoiceDate)
                    cmd.Parameters.AddWithValue("@terms", terms)
                    cmd.Parameters.AddWithValue("@due", due)
                    cmd.Parameters.AddWithValue("@cust", customerId)
                    cmd.Parameters.AddWithValue("@custname", p.CustomerName)
                    cmd.Parameters.AddWithValue("@svc", DbValue(service?.Id))
                    cmd.Parameters.AddWithValue("@pkg", DbValue(package?.Id))
                    cmd.Parameters.AddWithValue("@svcname", p.ServiceName)
                    cmd.Parameters.AddWithValue("@pkgname", NullIfEmpty(p.PackageName))
                    cmd.Parameters.AddWithValue("@cat", categoryId)
                    cmd.Parameters.AddWithValue("@total", p.InvoiceTotal)
                    cmd.Parameters.AddWithValue("@paid", p.AmountPaid)
                    cmd.Parameters.AddWithValue("@bal", p.BalanceAfter)
                    cmd.Parameters.AddWithValue("@paydate", DbValue(p.PaymentDate))
                    cmd.Parameters.AddWithValue("@pm", DbValue(methodId))
                    cmd.Parameters.AddWithValue("@refno", NullIfEmpty(p.ReferenceNo))
                    cmd.Parameters.AddWithValue("@status", p.PaymentStatus)
                    cmd.Parameters.AddWithValue("@dup", If(dup Is Nothing, 0, 1))
                    cmd.Parameters.AddWithValue("@dupof", If(dup Is Nothing, DBNull.Value, CObj(dup.Item1)))
                    cmd.Parameters.AddWithValue("@dupnote", If(dupNote Is Nothing, DBNull.Value, CObj(dupNote)))
                    cmd.Parameters.AddWithValue("@by", Session.CurrentUser.Id)
                    cmd.ExecuteNonQuery()
                    newId = cmd.LastInsertedId
                End Using

                Dim description As String = $"Imported {no} from Billing {p.SourceRef}: {p.InvoiceNo}, {p.CustomerName}, " &
                                            Formatters.Peso(p.AmountPaid) & If(dup Is Nothing, "", ". Flagged: " & dupNote) &
                                            If(newCustomer, ". New customer added.", "")
                AuditService.Log(conn, tx, AuditService.Actions.Import, RevenueTable, newId, Nothing,
                                 AuditService.Values("transaction_no", no, "source_ref", p.SourceRef, "invoice_no", p.InvoiceNo,
                                                     "customer_name", p.CustomerName, "customer_id", customerId, "customer_created", newCustomer,
                                                     "amount_paid", p.AmountPaid, "payment_date", If(p.PaymentDate.HasValue, CObj(p.PaymentDate.Value), Nothing),
                                                     "credit_terms_days", terms, "due_date", due,
                                                     "is_verified", False, "is_duplicate", dup IsNot Nothing,
                                                     "duplicate_of", If(dup Is Nothing, Nothing, dup.Item2)),
                                 description)
                tx.Commit()

                result.Imported += 1
                result.ImportedNumbers.Add(no)
                If dup IsNot Nothing Then result.Flagged += 1
                If newCustomer Then result.NewCustomers += 1
            End Using
        Catch ex As MySqlException When ex.Number = 1062 AndAlso ex.Message.IndexOf("uq_revenue_source", StringComparison.OrdinalIgnoreCase) >= 0
            ' Another PC imported it a moment ago.
            result.Skipped += 1
        Catch ex As MySqlException When ex.Number = 1644
            result.ClosedPeriod += 1
            result.Errors.Add($"{p.SourceRef} ({p.InvoiceNo}): {ex.Message}")
        Catch ex As MySqlException When ex.Number <> 0 AndAlso ex.Number <> 1042 AndAlso ex.Number <> 2013
            ' Bad data from the source (amounts that don't add up, unknown status...): skip this row, keep going.
            result.Failed += 1
            result.Errors.Add($"{p.SourceRef} ({p.InvoiceNo}): {ex.Message}")
        End Try
    End Sub

    Private Shared Function PeriodIsClosed(conn As MySqlConnection, tx As MySqlTransaction, d As Date) As Boolean
        Using cmd As New MySqlCommand("SELECT fn_period_is_closed(@d)", conn, tx)
            cmd.Parameters.AddWithValue("@d", d)
            Return Convert.ToInt32(cmd.ExecuteScalar()) = 1
        End Using
    End Function

    ''' <summary>
    ''' Terms the invoice already has from an earlier payment, so changing the default in Settings doesn't move the
    ''' due date of an invoice that is already here. Nothing for a new invoice.
    ''' </summary>
    Private Shared Function InvoiceTerms(conn As MySqlConnection, tx As MySqlTransaction, invoiceNo As String) As Integer?
        Using cmd As New MySqlCommand(
            "SELECT credit_terms_days FROM revenue_transactions WHERE invoice_no = @inv AND credit_terms_days IS NOT NULL " &
            "AND is_deleted = 0 ORDER BY id DESC LIMIT 1", conn, tx)
            cmd.Parameters.AddWithValue("@inv", invoiceNo)
            Dim v As Object = cmd.ExecuteScalar()
            Return If(v Is Nothing OrElse IsDBNull(v), CType(Nothing, Integer?), Convert.ToInt32(v))
        End Using
    End Function

    ''' <summary>
    ''' Customer with the same name (and the same contact number when both have one); created when missing.
    ''' Names alone aren't unique, so a different contact number means a different customer.
    ''' </summary>
    Private Shared Function FindOrCreateCustomer(conn As MySqlConnection, tx As MySqlTransaction, p As BillingPayment,
                                                 ByRef created As Boolean) As Integer
        created = False
        Const findSql As String =
            "SELECT id FROM customers WHERE full_name = @n " &
            "AND (@c = '' OR contact_no IS NULL OR contact_no = '' OR contact_no = @c) " &
            "ORDER BY (contact_no = @c) DESC, id LIMIT 1"
        Using cmd As New MySqlCommand(findSql, conn, tx)
            cmd.Parameters.AddWithValue("@n", p.CustomerName)
            cmd.Parameters.AddWithValue("@c", p.CustomerContact)
            Dim found As Object = cmd.ExecuteScalar()
            If found IsNot Nothing AndAlso Not IsDBNull(found) Then Return Convert.ToInt32(found)
        End Using
        Using cmd As New MySqlCommand(
            "INSERT INTO customers (full_name, contact_no, email, source) VALUES (@n, @c, @e, @s)", conn, tx)
            cmd.Parameters.AddWithValue("@n", p.CustomerName)
            cmd.Parameters.AddWithValue("@c", NullIfEmpty(p.CustomerContact))
            cmd.Parameters.AddWithValue("@e", NullIfEmpty(p.CustomerEmail))
            cmd.Parameters.AddWithValue("@s", BillingSystem)
            cmd.ExecuteNonQuery()
            created = True
            Return CInt(cmd.LastInsertedId)
        End Using
    End Function

    ''' <summary>
    ''' Earlier row (not deleted) with the same invoice, amount and payment date but another source ref.
    ''' Prefers a row that isn't itself flagged. Nothing when there is none or nothing was paid.
    ''' </summary>
    Private Shared Function FindLikelyDuplicate(conn As MySqlConnection, tx As MySqlTransaction, p As BillingPayment) As Tuple(Of Integer, String)
        If p.AmountPaid <= 0D OrElse Not p.PaymentDate.HasValue Then Return Nothing
        Const sql As String =
            "SELECT id, transaction_no FROM revenue_transactions " &
            "WHERE invoice_no = @inv AND amount_paid = @amt AND payment_date = @d AND source_ref <> @ref AND is_deleted = 0 AND is_rejected = 0 " &
            "ORDER BY is_duplicate, id LIMIT 1"
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@inv", p.InvoiceNo)
            cmd.Parameters.AddWithValue("@amt", p.AmountPaid)
            cmd.Parameters.AddWithValue("@d", p.PaymentDate.Value)
            cmd.Parameters.AddWithValue("@ref", p.SourceRef)
            Using r = cmd.ExecuteReader()
                If r.Read() Then Return Tuple.Create(Convert.ToInt32(r("id")), Convert.ToString(r("transaction_no")))
            End Using
        End Using
        Return Nothing
    End Function

    ''' <summary>
    ''' Takes the next REV- / EXP- / JE- number inside the caller's transaction (rolled back with it):
    ''' UPDATE ... SET next_no = LAST_INSERT_ID(next_no) + 1, then SELECT LAST_INSERT_ID().
    ''' </summary>
    Friend Shared Function NextNumber(conn As MySqlConnection, tx As MySqlTransaction, docType As String) As String
        Using cmd As New MySqlCommand("UPDATE document_sequences SET next_no = LAST_INSERT_ID(next_no) + 1 WHERE doc_type = @t", conn, tx)
            cmd.Parameters.AddWithValue("@t", docType)
            If cmd.ExecuteNonQuery() <> 1 Then
                Throw New InvalidOperationException($"document_sequences has no '{docType}' row. Run database\seed.sql.")
            End If
        End Using
        Using cmd As New MySqlCommand("SELECT LAST_INSERT_ID() AS n, prefix, pad_length FROM document_sequences WHERE doc_type = @t", conn, tx)
            cmd.Parameters.AddWithValue("@t", docType)
            Using r = cmd.ExecuteReader()
                r.Read()
                Dim n As Long = Convert.ToInt64(r("n"))
                Return Convert.ToString(r("prefix")) & n.ToString(Globalization.CultureInfo.InvariantCulture).PadLeft(Convert.ToInt32(r("pad_length")), "0"c)
            End Using
        End Using
    End Function

    Private Shared Function NullIfEmpty(value As String) As Object
        Return If(String.IsNullOrWhiteSpace(value), DBNull.Value, CObj(value.Trim()))
    End Function

    Private Shared Function DbValue(Of T As Structure)(value As T?) As Object
        Return If(value.HasValue, CObj(value.Value), DBNull.Value)
    End Function

#End Region

#Region "Lookups (matched by name)"

    Private NotInheritable Class LookupItem
        Public Id As Integer
        Public CategoryId As Integer?
    End Class

    ''' <summary>Services, packages and payment methods by name (case-insensitive), read once per Refresh.</summary>
    Private NotInheritable Class Lookups
        Private ReadOnly _services As New Dictionary(Of String, LookupItem)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _packages As New Dictionary(Of String, LookupItem)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _methods As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Public FallbackCategoryId As Integer
        ''' <summary>Settings > General > Default credit terms.</summary>
        Public DefaultTermsDays As Integer = CreditTerms.DefaultDays

        Public Function Service(name As String) As LookupItem
            Dim item As LookupItem = Nothing
            Return If(String.IsNullOrEmpty(name) OrElse Not _services.TryGetValue(name, item), Nothing, item)
        End Function

        Public Function Package(name As String) As LookupItem
            Dim item As LookupItem = Nothing
            Return If(String.IsNullOrEmpty(name) OrElse Not _packages.TryGetValue(name, item), Nothing, item)
        End Function

        Public Function Method(name As String) As Integer?
            Dim id As Integer
            If String.IsNullOrEmpty(name) OrElse Not _methods.TryGetValue(name, id) Then Return Nothing
            Return id
        End Function

        Public Shared Function Load(conn As MySqlConnection) As Lookups
            Dim l As New Lookups()
            Using cmd As New MySqlCommand("SELECT id, name, revenue_category_id FROM services", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        l._services(Convert.ToString(r("name"))) = New LookupItem With {.Id = Convert.ToInt32(r("id")), .CategoryId = Convert.ToInt32(r("revenue_category_id"))}
                    End While
                End Using
            End Using
            Using cmd As New MySqlCommand("SELECT id, name, revenue_category_id FROM packages", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        l._packages(Convert.ToString(r("name"))) = New LookupItem With {.Id = Convert.ToInt32(r("id")), .CategoryId = Convert.ToInt32(r("revenue_category_id"))}
                    End While
                End Using
            End Using
            Using cmd As New MySqlCommand("SELECT id, name FROM payment_methods", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        l._methods(Convert.ToString(r("name"))) = Convert.ToInt32(r("id"))
                    End While
                End Using
            End Using
            Using cmd As New MySqlCommand("SELECT default_credit_terms_days FROM studio_settings WHERE id = 1", conn)
                Dim days As Object = cmd.ExecuteScalar()
                If days IsNot Nothing AndAlso Not IsDBNull(days) Then l.DefaultTermsDays = Convert.ToInt32(days)
            End Using
            ' Income that matches no service or package goes to "Other Income" (or the first category).
            Using cmd As New MySqlCommand(
                "SELECT id FROM revenue_categories ORDER BY (name = @n) DESC, is_active DESC, sort_order, id LIMIT 1", conn)
                cmd.Parameters.AddWithValue("@n", FallbackCategory)
                Dim id As Object = cmd.ExecuteScalar()
                If id Is Nothing OrElse IsDBNull(id) Then
                    Throw New InvalidOperationException("There are no revenue categories. Add one in Settings > Categories before importing.")
                End If
                l.FallbackCategoryId = Convert.ToInt32(id)
            End Using
            Return l
        End Function
    End Class

#End Region

#Region "Inventory System (Phase 5)"

    ''' <summary>Imports every Inventory purchase not in LenSync yet. A second Refresh imports nothing.</summary>
    Public Shared Function RefreshFromInventory() As InventoryImportResult
        If Not Session.IsLoggedIn Then Throw New InvalidOperationException("Log in before refreshing from Inventory.")
        Dim result As New InventoryImportResult()
        Using conn = Db.GetConnection()
            Dim source As List(Of InventoryPurchase) = ReadInventoryPurchases(conn, Nothing)
            Dim known As HashSet(Of String) = ImportedInventoryRefs(conn)
            Dim lookups As ExpenseLookups = ExpenseLookups.Load(conn)
            For Each p In source
                If known.Contains(p.SourceRef) Then
                    result.Skipped += 1
                Else
                    ImportPurchase(conn, p, lookups, result)
                    known.Add(p.SourceRef)
                End If
            Next
            If result.Imported + result.Flagged + result.Failed + result.ClosedPeriod > 0 Then AuditService.Log(conn, Nothing, AuditService.Actions.Import, ExpenseTable, Nothing, Nothing,
                             AuditService.Values("source", InventorySystem, "imported", result.Imported, "skipped", result.Skipped,
                                                 "flagged", result.Flagged, "closed_period", result.ClosedPeriod,
                                                 "failed", result.Failed, "new_suppliers", result.NewSuppliers,
                                                 "unknown_categories", result.UnknownCategories),
                             "Refresh from Inventory: " & result.Summary)
        End Using
        AppLog.Info("Refresh from Inventory: " & result.Summary &
                    If(result.ImportedNumbers.Count > 0, " (" & String.Join(", ", result.ImportedNumbers) & ")", ""))
        For Each e In result.Errors
            AppLog.Warn("Inventory import: " & e)
        Next
        Return result
    End Function

    ''' <summary>"View purchase record": the purchase as the Inventory System has it, or Nothing when it is gone.</summary>
    Public Shared Function GetInventoryPurchase(sourceRef As String) As InventoryPurchase
        If String.IsNullOrWhiteSpace(sourceRef) Then Return Nothing
        Using conn = Db.GetConnection()
            Return ReadInventoryPurchases(conn, sourceRef).FirstOrDefault()
        End Using
    End Function

    ''' <summary>
    ''' Every purchase the Inventory System has recorded, oldest first (or just the one with sourceRef).
    ''' THE part to replace when the real Inventory System is connected.
    ''' </summary>
    Private Shared Function ReadInventoryPurchases(conn As MySqlConnection, sourceRef As String) As List(Of InventoryPurchase)
        Dim sql As String =
            "SELECT id, source_ref, purchase_ref_no, supplier_name, item_description, category_name, purchase_date, " &
            "       quantity, unit_price, total_amount, amount_paid, payment_method, payment_status, due_date, recorded_at " &
            "FROM inventory_purchases " &
            If(sourceRef Is Nothing, "", "WHERE source_ref = @ref ") & "ORDER BY recorded_at, id"
        Dim list As New List(Of InventoryPurchase)
        Using cmd As New MySqlCommand(sql, conn)
            If sourceRef IsNot Nothing Then cmd.Parameters.AddWithValue("@ref", sourceRef)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    list.Add(New InventoryPurchase With {
                        .StagingId = Convert.ToInt32(r("id")),
                        .SourceRef = Text(r("source_ref")),
                        .PurchaseRefNo = Text(r("purchase_ref_no")),
                        .SupplierName = Text(r("supplier_name")),
                        .ItemDescription = Text(r("item_description")),
                        .CategoryName = Text(r("category_name")),
                        .PurchaseDate = Convert.ToDateTime(r("purchase_date")).Date,
                        .Quantity = Convert.ToDecimal(r("quantity")),
                        .UnitPrice = Convert.ToDecimal(r("unit_price")),
                        .TotalAmount = Convert.ToDecimal(r("total_amount")),
                        .AmountPaid = Convert.ToDecimal(r("amount_paid")),
                        .PaymentMethod = Text(r("payment_method")),
                        .PaymentStatus = Text(r("payment_status")),
                        .DueDate = If(IsDBNull(r("due_date")), CType(Nothing, Date?), Convert.ToDateTime(r("due_date")).Date),
                        .RecordedAt = Convert.ToDateTime(r("recorded_at"))})
                End While
            End Using
        End Using
        Return list
    End Function

    Private Shared Function ImportedInventoryRefs(conn As MySqlConnection) As HashSet(Of String)
        Dim refs As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Using cmd As New MySqlCommand("SELECT source_ref FROM expense_transactions WHERE source = @s AND source_ref IS NOT NULL", conn)
            cmd.Parameters.AddWithValue("@s", InventorySystem)
            Using r = cmd.ExecuteReader()
                While r.Read()
                    refs.Add(Convert.ToString(r(0)))
                End While
            End Using
        End Using
        Return refs
    End Function

    Private Shared Sub ImportPurchase(conn As MySqlConnection, p As InventoryPurchase, lookups As ExpenseLookups, result As InventoryImportResult)
        Try
            Using tx = conn.BeginTransaction()
                If PeriodIsClosed(conn, tx, p.PurchaseDate) Then
                    result.ClosedPeriod += 1
                    result.Errors.Add($"{p.SourceRef} ({p.PurchaseRefNo}) is dated {p.PurchaseDate:yyyy-MM-dd}, inside a closed accounting period: not imported.")
                    Return   ' Dispose rolls back
                End If

                Dim newSupplier As Boolean
                Dim supplierId As Integer? = FindOrCreateSupplier(conn, tx, p.SupplierName, newSupplier)
                Dim categoryId As Integer
                Dim knownCategory As Boolean = lookups.TryCategory(p.CategoryName, categoryId)
                If Not knownCategory Then categoryId = lookups.FallbackCategoryId
                Dim methodId As Integer? = lookups.Method(p.PaymentMethod)
                Dim dup As Tuple(Of Integer, String) = FindLikelyDuplicatePurchase(conn, tx, p)
                Dim no As String = NextNumber(conn, tx, "EXP")
                Dim dupNote As String = If(dup Is Nothing, Nothing, "Same supplier, amount and date as " & dup.Item2)
                Dim notes As String = If(knownCategory, Nothing,
                                         $"Inventory category ""{p.CategoryName}"" is not set up here; filed under {FallbackExpenseCategory}.")

                Const insertSql As String =
                    "INSERT INTO expense_transactions " &
                    " (transaction_no, source, source_ref, inventory_purchase_id, reference_no, expense_name, supplier_id, supplier_name, " &
                    "  expense_category_id, expense_date, credit_terms_days, due_date, quantity, unit_price, total_amount, " &
                    "  is_verified, is_duplicate, duplicate_of_id, duplicate_note, notes, created_by, created_at) " &
                    "VALUES (@no, @src, @ref, @ipid, @refno, @name, @sup, @supname, @cat, @date, @terms, @due, @qty, @unit, @total, " &
                    "        0, @dup, @dupof, @dupnote, @notes, @by, NOW())"
                Dim newId As Long
                Using cmd As New MySqlCommand(insertSql, conn, tx)
                    cmd.Parameters.AddWithValue("@no", no)
                    cmd.Parameters.AddWithValue("@src", InventorySystem)
                    cmd.Parameters.AddWithValue("@ref", p.SourceRef)
                    cmd.Parameters.AddWithValue("@ipid", DbValue(p.StagingId))
                    cmd.Parameters.AddWithValue("@refno", NullIfEmpty(p.PurchaseRefNo))
                    cmd.Parameters.AddWithValue("@name", p.ItemDescription)
                    cmd.Parameters.AddWithValue("@sup", DbValue(supplierId))
                    cmd.Parameters.AddWithValue("@supname", NullIfEmpty(p.SupplierName))
                    cmd.Parameters.AddWithValue("@cat", categoryId)
                    cmd.Parameters.AddWithValue("@date", p.PurchaseDate)
                    cmd.Parameters.AddWithValue("@terms", DbValue(CreditTerms.FromDueDate(p.PurchaseDate, p.DueDate)))
                    cmd.Parameters.AddWithValue("@due", DbValue(p.DueDate))
                    cmd.Parameters.AddWithValue("@qty", p.Quantity)
                    cmd.Parameters.AddWithValue("@unit", p.UnitPrice)
                    cmd.Parameters.AddWithValue("@total", p.TotalAmount)
                    cmd.Parameters.AddWithValue("@dup", If(dup Is Nothing, 0, 1))
                    cmd.Parameters.AddWithValue("@dupof", If(dup Is Nothing, DBNull.Value, CObj(dup.Item1)))
                    cmd.Parameters.AddWithValue("@dupnote", If(dupNote Is Nothing, DBNull.Value, CObj(dupNote)))
                    cmd.Parameters.AddWithValue("@notes", If(notes Is Nothing, DBNull.Value, CObj(notes)))
                    cmd.Parameters.AddWithValue("@by", Session.CurrentUser.Id)
                    cmd.ExecuteNonQuery()
                    newId = cmd.LastInsertedId
                End Using
                ' What Inventory says was paid becomes the bill's first payment: dated the purchase date, linked to
                ' the purchase's reference (never imported twice). Later payments are recorded in LenSync.
                Dim paid As Decimal = Math.Min(p.AmountPaid, p.TotalAmount)
                If paid > 0D Then
                    ExpenseRepository.InsertPayment(conn, tx, CInt(newId), p.PurchaseDate, paid, methodId, Nothing, Nothing,
                                                    ExpenseRules.PaymentSourceInventory, p.SourceRef, isInitial:=True)
                End If

                Dim description As String = $"Imported {no} from Inventory {p.SourceRef}: {p.PurchaseRefNo}, {p.SupplierName}, " &
                                            $"{p.ItemDescription}, {Formatters.Peso(p.TotalAmount)}" &
                                            If(dup Is Nothing, "", ". Flagged: " & dupNote) &
                                            If(newSupplier, ". New supplier added.", "") &
                                            If(knownCategory, "", ". " & notes)
                AuditService.Log(conn, tx, AuditService.Actions.Import, ExpenseTable, newId, Nothing,
                                 AuditService.Values("transaction_no", no, "source_ref", p.SourceRef, "purchase_ref_no", p.PurchaseRefNo,
                                                     "supplier_name", p.SupplierName, "supplier_created", newSupplier,
                                                     "category", If(knownCategory, p.CategoryName, FallbackExpenseCategory),
                                                     "total_amount", p.TotalAmount, "amount_paid", p.AmountPaid,
                                                     "purchase_date", p.PurchaseDate,
                                                     "due_date", If(p.DueDate.HasValue, CObj(p.DueDate.Value), Nothing), "is_verified", False,
                                                     "is_duplicate", dup IsNot Nothing, "duplicate_of", If(dup Is Nothing, Nothing, dup.Item2)),
                                 description)
                tx.Commit()

                result.Imported += 1
                result.ImportedNumbers.Add(no)
                If dup IsNot Nothing Then result.Flagged += 1
                If newSupplier Then result.NewSuppliers += 1
                If Not knownCategory Then result.UnknownCategories += 1
            End Using
        Catch ex As MySqlException When ex.Number = 1062 AndAlso ex.Message.IndexOf("uq_expense_source", StringComparison.OrdinalIgnoreCase) >= 0
            result.Skipped += 1   ' another PC imported it a moment ago
        Catch ex As MySqlException When ex.Number = 1644
            result.ClosedPeriod += 1
            result.Errors.Add($"{p.SourceRef} ({p.PurchaseRefNo}): {ex.Message}")
        Catch ex As MySqlException When ex.Number <> 0 AndAlso ex.Number <> 1042 AndAlso ex.Number <> 2013
            result.Failed += 1
            result.Errors.Add($"{p.SourceRef} ({p.PurchaseRefNo}): {ex.Message}")
        End Try
    End Sub

    ''' <summary>Supplier with this name (case-insensitive), created when missing. Nothing for a blank name.</summary>
    Private Shared Function FindOrCreateSupplier(conn As MySqlConnection, tx As MySqlTransaction, name As String,
                                                 ByRef created As Boolean) As Integer?
        created = False
        If String.IsNullOrWhiteSpace(name) Then Return Nothing
        Using cmd As New MySqlCommand("SELECT id FROM suppliers WHERE name = @n LIMIT 1", conn, tx)
            cmd.Parameters.AddWithValue("@n", name.Trim())
            Dim found As Object = cmd.ExecuteScalar()
            If found IsNot Nothing AndAlso Not IsDBNull(found) Then Return Convert.ToInt32(found)
        End Using
        Using cmd As New MySqlCommand("INSERT INTO suppliers (name, notes) VALUES (@n, @notes)", conn, tx)
            cmd.Parameters.AddWithValue("@n", name.Trim())
            cmd.Parameters.AddWithValue("@notes", "Added by Refresh from Inventory")
            cmd.ExecuteNonQuery()
            created = True
            Return CInt(cmd.LastInsertedId)
        End Using
    End Function

    ''' <summary>Earlier purchase (not deleted) with the same supplier, total and date but another source ref.</summary>
    Private Shared Function FindLikelyDuplicatePurchase(conn As MySqlConnection, tx As MySqlTransaction, p As InventoryPurchase) As Tuple(Of Integer, String)
        Const sql As String =
            "SELECT id, transaction_no FROM expense_transactions " &
            "WHERE source = @src AND supplier_name = @sup AND total_amount = @amt AND expense_date = @d " &
            "  AND source_ref <> @ref AND is_deleted = 0 AND is_rejected = 0 " &
            "ORDER BY is_duplicate, id LIMIT 1"
        Using cmd As New MySqlCommand(sql, conn, tx)
            cmd.Parameters.AddWithValue("@src", InventorySystem)
            cmd.Parameters.AddWithValue("@sup", p.SupplierName)
            cmd.Parameters.AddWithValue("@amt", p.TotalAmount)
            cmd.Parameters.AddWithValue("@d", p.PurchaseDate)
            cmd.Parameters.AddWithValue("@ref", p.SourceRef)
            Using r = cmd.ExecuteReader()
                If r.Read() Then Return Tuple.Create(Convert.ToInt32(r("id")), Convert.ToString(r("transaction_no")))
            End Using
        End Using
        Return Nothing
    End Function

    ''' <summary>Expense categories and payment methods by name (case-insensitive), read once per Refresh.</summary>
    Private NotInheritable Class ExpenseLookups
        Private ReadOnly _categories As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _methods As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
        Public FallbackCategoryId As Integer

        Public Function TryCategory(name As String, ByRef id As Integer) As Boolean
            Return Not String.IsNullOrEmpty(name) AndAlso _categories.TryGetValue(name, id)
        End Function

        Public Function Method(name As String) As Integer?
            Dim id As Integer
            If String.IsNullOrEmpty(name) OrElse Not _methods.TryGetValue(name, id) Then Return Nothing
            Return id
        End Function

        Public Shared Function Load(conn As MySqlConnection) As ExpenseLookups
            Dim l As New ExpenseLookups()
            Using cmd As New MySqlCommand("SELECT id, name FROM expense_categories", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        l._categories(Convert.ToString(r("name"))) = Convert.ToInt32(r("id"))
                    End While
                End Using
            End Using
            Using cmd As New MySqlCommand("SELECT id, name FROM payment_methods", conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        l._methods(Convert.ToString(r("name"))) = Convert.ToInt32(r("id"))
                    End While
                End Using
            End Using
            Using cmd As New MySqlCommand(
                "SELECT id FROM expense_categories ORDER BY (name = @n) DESC, is_active DESC, sort_order, id LIMIT 1", conn)
                cmd.Parameters.AddWithValue("@n", FallbackExpenseCategory)
                Dim id As Object = cmd.ExecuteScalar()
                If id Is Nothing OrElse IsDBNull(id) Then
                    Throw New InvalidOperationException("There are no expense categories. Add one in Settings > Categories before importing.")
                End If
                l.FallbackCategoryId = Convert.ToInt32(id)
            End Using
            Return l
        End Function
    End Class

#End Region

End Class
