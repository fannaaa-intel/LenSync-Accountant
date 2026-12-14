Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.Drawing.Printing
Imports System.IO
Imports System.Linq
Imports System.Reflection
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Windows.Forms
Imports ClosedXML.Excel
Imports LenSyncAccounting
Imports MySql.Data.MySqlClient
Imports PdfSharp.Pdf
Imports PdfSharp.Pdf.Content
Imports PdfSharp.Pdf.Content.Objects
Imports PdfSharp.Pdf.IO

' Phase 6 checks (exports and printing) against the TEST database (run.ps1 rebuilds it from schema.sql +
' seed.sql first). The real screens are opened off-screen (ucRevenue, ucExpenses, ucJournalEntries), filtered
' and sorted like a user would, then their ExportTable goes through ExportService to .xlsx / .pdf. The files
' are opened again (ClosedXML, PDFsharp) and compared with the screen. Samples are written to the folder in
' LENSYNC_SAMPLES (tools\samples, git-ignored) or a temp folder. Exit code = failures.
Module Phase6Tests
    Private _passed As Integer
    Private _failed As Integer
    Private _out As String

    <STAThread>
    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Application.EnableVisualStyles()
        Console.WriteLine("database: " & Db.DatabaseName)
        If Not Db.DatabaseName.EndsWith("_test", StringComparison.OrdinalIgnoreCase) Then
            Console.Error.WriteLine("Refusing to run: these tests change data. Point the config at a *_test database.")
            Environment.Exit(99)
        End If
        _out = Environment.GetEnvironmentVariable("LENSYNC_SAMPLES")
        If String.IsNullOrEmpty(_out) Then _out = Path.Combine(Path.GetTempPath(), "LenSyncPhase6Tests")
        Directory.CreateDirectory(_out)
        Console.WriteLine("samples: " & _out)
        Dim originalName As String = Scalar(Of String)("SELECT studio_name FROM studio_settings WHERE id = 1")
        ' The host forms are off-screen: a modal message would wait forever. Log it as a failure and close it.
        Dim closer As New System.Windows.Forms.Timer With {.Interval = 500}
        AddHandler closer.Tick,
            Sub()
                For Each f As Form In Application.OpenForms.Cast(Of Form)().ToList()
                    If TypeOf f Is frmMessage Then
                        Fail("unexpected message box: " & f.Text, String.Join(" / ", AllText(f)))
                        f.Close()
                    End If
                Next
            End Sub
        closer.Start()
        ' And never hang a batch run.
        Dim watchdog As New Thread(Sub()
                                       Thread.Sleep(TimeSpan.FromMinutes(6))
                                       Console.WriteLine("FAILED: Phase 6 tests timed out after 6 minutes")
                                       Console.Out.Flush()
                                       Environment.Exit(98)
                                   End Sub) With {.IsBackground = True}
        watchdog.Start()
        Try
            RunAll(UserRepository.GetByUsername("admin"), UserRepository.GetByUsername("staff1"), originalName)
        Catch ex As Exception
            Fail("unexpected exception", ex.ToString())
        Finally
            Try
                Exec("UPDATE studio_settings SET studio_name = @v WHERE id = 1", originalName)
            Catch
            End Try
        End Try
        Console.WriteLine()
        Console.WriteLine($"{_passed} passed, {_failed} failed")
        Environment.Exit(_failed)
    End Sub

    Private Sub RunAll(admin As User, staff As User, studioName As String)
        LogIn(admin)
        Dim auditStart As Long = Scalar(Of Long)("SELECT COALESCE(MAX(id), 0) FROM audit_log")

        ' ---------------------------------------------------------------------------------------------
        Section("1. Income: filtered + sorted grid → xlsx, re-opened with ClosedXML")
        Dim rev As New ucRevenue(Nothing, studioName)
        Dim revForm As Form = Host(rev)
        WaitLoaded(Function() rev.IsLoading, Sub(h) AddHandler rev.DataLoaded, h)
        rev.SetPreset(ucRevenue.DatePreset.Year)
        WaitLoaded(Function() rev.IsLoading, Sub(h) AddHandler rev.DataLoaded, h)
        PickFacet(rev, "Review", 2)   ' Verified
        WaitLoaded(Function() rev.IsLoading, Sub(h) AddHandler rev.DataLoaded, h)
        Dim grid As DataGridView = FindGrid(rev)
        grid.Sort(grid.Columns("colTotal"), System.ComponentModel.ListSortDirection.Descending)
        Dim data As RevenuePageData = rev.Data
        Console.WriteLine($"   income rows on screen: {grid.Rows.Count} (filter {rev.CurrentFilter.FromDate:yyyy-MM-dd}..{rev.CurrentFilter.ToExclusive:yyyy-MM-dd}, review {rev.CurrentFilter.Review})")
        Check("the Income grid has verified rows to export", grid.Rows.Count > 1 AndAlso rev.CurrentFilter.Review = RevenueReview.Approved)

        Dim table As ExportTable = rev.BuildExportTable()
        Check("table: one row per grid row; visible columns, plus those hidden only for lack of room", table.Rows.Count = grid.Rows.Count AndAlso
              table.Columns.Count = grid.Columns.Cast(Of DataGridViewColumn)().Count(Function(c) c.Visible OrElse CStr(c.Tag) = "export"))
        Check("filter lines name the period, tab, filters and sort",
              table.FilterLines.Any(Function(l) l.StartsWith("Period: ")) AndAlso table.FilterLines.Any(Function(l) l.Contains("Review = Approved")) AndAlso
              table.FilterLines.Any(Function(l) l.StartsWith("Sorted by Total, largest first")), String.Join(" | ", table.FilterLines))
        Dim fileName As String = rev.ExportFileName()
        Check("default file name Receivables_<from>_to_<to>", Regex.IsMatch(fileName, "^Receivables_\d{4}-\d{2}-\d{2}_to_\d{4}-\d{2}-\d{2}$"), fileName)
        Dim header As ExportHeader = ExportHeader.Load()
        Check("studio header comes from studio_settings", header.StudioName = studioName AndAlso header.GeneratedBy.Contains("admin"), header.StudioName)

        Dim xlsx As String = Path.Combine(_out, fileName & ".xlsx")
        ExportService.Export(table, header, ExportFormat.Excel, xlsx)
        ExportService.LogExport(table, ExportService.ActionExport, "Excel", Path.GetFileName(xlsx))
        Dim invoices As List(Of RevenueRow) = ucRevenue.InvoicesForTotals(data.Rows)
        Using wb As New XLWorkbook(xlsx)
            Dim ws As IXLWorksheet = wb.Worksheet(1)
            Check("sheet name = screen name", ws.Name = "Receivables", ws.Name)
            Dim hr As Integer = FindRow(ws, 1, "Transaction ID")
            Check("header row found, bold and frozen", hr > 0 AndAlso ws.Cell(hr, 1).Style.Font.Bold AndAlso ws.SheetView.SplitRow = hr, $"row {hr}, split {ws.SheetView.SplitRow}")
            Check("studio name and title above the table", CStr(ws.Cell(1, 1).GetString()) = studioName AndAlso
                  ws.Range(1, 1, hr, 1).Cells().Any(Function(c) c.GetString() = AppScreens.Title(AppScreen.Income) & " — All transactions"))
            Dim totalsRow As Integer = FindRowStarting(ws, 1, "Total:", hr + 1)
            Dim dataRows As Integer = totalsRow - hr - 1
            Check($"row count matches the screen ({grid.Rows.Count})", dataRows = grid.Rows.Count, $"xlsx {dataRows}")
            Dim colTotal As Integer = HeaderCol(ws, hr, "Total"), colPaid As Integer = HeaderCol(ws, hr, "Paid")
            Dim colBal As Integer = HeaderCol(ws, hr, "Balance"), colDate As Integer = HeaderCol(ws, hr, "Payment Date")
            Check("amounts are numbers in ₱#,##0.00", ws.Cell(hr + 1, colTotal).DataType = XLDataType.Number AndAlso
                  ws.Cell(hr + 1, colTotal).Style.NumberFormat.Format = ExportService.ExcelPesoFormat)
            Dim firstDate As IXLCell = ws.Range(hr + 1, colDate, totalsRow - 1, colDate).Cells().FirstOrDefault(Function(c) c.DataType = XLDataType.DateTime)
            Check("payment dates are real dates", firstDate IsNot Nothing)
            Check("rows keep the screen's sort (first 3 transaction IDs)",
                  Enumerable.Range(0, 3).All(Function(i) ws.Cell(hr + 1 + i, 1).GetString() = CStr(grid.Rows(i).Cells("colNo").Value)))
            Dim tTotal As Decimal = CDec(ws.Cell(totalsRow, colTotal).GetDouble())
            Dim tPaid As Decimal = CDec(ws.Cell(totalsRow, colPaid).GetDouble())
            Dim tBal As Decimal = CDec(ws.Cell(totalsRow, colBal).GetDouble())
            Check("totals row = invoice totals on screen (each invoice once)",
                  tTotal = invoices.Sum(Function(r) r.InvoiceTotal) AndAlso tPaid = invoices.Sum(Function(r) r.InvoicePaid) AndAlso
                  tBal = invoices.Sum(Function(r) r.InvoiceBalance), $"{tTotal} / {tPaid} / {tBal}")
            Check("totals: Paid + Balance = Total", tPaid + tBal = tTotal)
            Dim revCell As IXLCell = ws.Column(1).CellsUsed().FirstOrDefault(Function(c) c.GetString() = "Revenue (approved)")
            Check("summary repeats the screen's Revenue figure", revCell IsNot Nothing AndAlso
                  revCell.CellRight().GetString().StartsWith(Formatters.Peso(data.Summary.TotalRevenue)), revCell?.CellRight().GetString())
            Dim outCell As IXLCell = ws.Column(1).CellsUsed().FirstOrDefault(Function(c) c.GetString().StartsWith("Outstanding"))
            Check("summary repeats Outstanding", outCell IsNot Nothing AndAlso outCell.CellRight().GetString().StartsWith(Formatters.Peso(data.Summary.Outstanding)))
        End Using

        ' ---------------------------------------------------------------------------------------------
        Section("2. Income PDF: pages, studio name, ₱, header row repeated")
        Dim pdfTable As ExportTable = table
        rev.SetPreset(ucRevenue.DatePreset.AllDates)
        WaitLoaded(Function() rev.IsLoading, Sub(h) AddHandler rev.DataLoaded, h)
        PickFacet(rev, "Review", 0)
        WaitLoaded(Function() rev.IsLoading, Sub(h) AddHandler rev.DataLoaded, h)
        Dim allTable As ExportTable = rev.BuildExportTable()
        Dim pdf As String = Path.Combine(_out, rev.ExportFileName() & ".pdf")
        ExportService.Export(allTable, header, ExportFormat.Pdf, pdf)
        Dim pages As List(Of String) = PdfPages(pdf)
        Console.WriteLine($"   {allTable.Rows.Count} rows → {pages.Count} page(s), {New FileInfo(pdf).Length:#,##0} bytes")
        Check("PDF has pages", pages.Count > 0)
        Check("page 1 has the studio name, title and filters", pages.Count > 0 AndAlso pages(0).Contains(studioName) AndAlso
              pages(0).Contains(AppScreens.Title(AppScreen.Income)) AndAlso pages(0).Contains("Period: All dates"))
        Check("amounts show the peso sign (₱ in Segoe UI)", pages.Any(Function(p) p.Contains("₱")))
        Check("footer on every page: product name and Page X of Y",
              Enumerable.Range(0, pages.Count).All(Function(i) AlNum(pages(i)).Contains(AlNum(ExportService.FooterText)) AndAlso AlNum(pages(i)).Contains($"Page{i + 1}of{pages.Count}")),
              String.Join(" || ", pages.Select(Function(p) p.Substring(Math.Max(0, p.IndexOf("LenSync")), Math.Min(70, p.Length - Math.Max(0, p.IndexOf("LenSync")))))))
        If pages.Count > 1 Then
            Check("header row repeats on page 2", pages(1).Contains("Transaction ID") AndAlso pages(1).Contains("Customer"))
        Else
            Check("all-dates income list spans more than one page (seed data)", False, "only 1 page")
        End If
        Check("Unverified rows are listed and marked", allTable.Rows.Any(Function(r) r.Mark = ExportRowMark.Unverified))
        ExportService.LogExport(allTable, ExportService.ActionExport, "PDF", Path.GetFileName(pdf))

        ' ---------------------------------------------------------------------------------------------
        Section("3. Print: preview pages with the same header and footer")
        Using doc As New ExportPrintDocument(allTable, header)
            Dim preview As New PreviewPrintController()
            doc.PrintController = preview
            doc.Print()
            Dim shots As PreviewPageInfo() = preview.GetPreviewPageInfo()
            Console.WriteLine($"   print preview: {shots.Length} page(s), landscape={doc.DefaultPageSettings.Landscape}")
            Check("print preview has pages, landscape", shots.Length >= 1 AndAlso shots.Length = doc.PageCount AndAlso doc.DefaultPageSettings.Landscape)
            For i As Integer = 0 To Math.Min(1, shots.Length - 1)
                SavePreview(shots(i).Image, Path.Combine(_out, $"print_preview_page{i + 1}.png"))
            Next
            For Each s In shots
                s.Image.Dispose()
            Next
        End Using
        revForm.Close()

        ' ---------------------------------------------------------------------------------------------
        Section("4. Expenses (Operating tab) → xlsx + PDF")
        Dim exp As New ucExpenses(Nothing, studioName)
        Dim expForm As Form = Host(exp)
        WaitLoaded(Function() exp.IsLoading, Sub(h) AddHandler exp.DataLoaded, h)
        exp.SourceTab = ExpenseSource.Operating
        WaitLoaded(Function() exp.IsLoading, Sub(h) AddHandler exp.DataLoaded, h)
        exp.SetPreset(ucRevenue.DatePreset.Year)
        WaitLoaded(Function() exp.IsLoading, Sub(h) AddHandler exp.DataLoaded, h)
        Dim eGrid As DataGridView = FindGrid(exp)
        Dim eTable As ExportTable = exp.BuildExportTable()
        Check("Operating tab: Due Date exported, Qty × Price and Source (hidden) not",
              eTable.ColumnIndex("Due Date") >= 0 AndAlso eTable.ColumnIndex("Qty × Price") < 0 AndAlso eTable.ColumnIndex("Source") < 0,
              String.Join(", ", eTable.Columns.Select(Function(c) c.Header)))
        Check("Tab line says Operating expenses", eTable.FilterLines.Contains("Tab: Operating expenses"))
        Dim eName As String = exp.ExportFileName()
        Check("default file name Payables_Operating_…", eName.StartsWith("Payables_Operating_"), eName)
        Dim expXlsx As String = Path.Combine(_out, eName & ".xlsx")
        ExportService.Export(eTable, header, ExportFormat.Excel, expXlsx)
        Using wb As New XLWorkbook(expXlsx)
            Dim ws As IXLWorksheet = wb.Worksheet(1)
            Dim hr As Integer = FindRow(ws, 1, "Transaction ID")
            Dim tr As Integer = FindRowStarting(ws, 1, "Total:", hr + 1)
            Dim expected As Decimal = exp.Data.Rows.Where(Function(r) Not r.IsDeleted).Sum(Function(r) r.TotalAmount)
            Dim got As Decimal = CDec(ws.Cell(tr, HeaderCol(ws, hr, "Total")).GetDouble())
            Check($"Expenses row count matches the screen ({eGrid.Rows.Count})", tr - hr - 1 = eGrid.Rows.Count, $"xlsx {tr - hr - 1}")
            Check("Expenses totals row matches the rows on screen", got = expected, $"{got} vs {expected}")
            Dim totCell As IXLCell = ws.Column(1).CellsUsed().FirstOrDefault(Function(c) c.GetString() = "Total Expenses (approved)")
            Check("summary repeats Total Expenses", totCell IsNot Nothing AndAlso totCell.CellRight().GetString().StartsWith(Formatters.Peso(exp.Data.Summary.TotalExpenses)))
        End Using
        Dim expPdf As String = Path.Combine(_out, eName & ".pdf")
        ExportService.Export(eTable, header, ExportFormat.Pdf, expPdf)
        Check("Expenses PDF has pages and the studio name", PdfPages(expPdf).FirstOrDefault()?.Contains(studioName))
        expForm.Close()

        ' ---------------------------------------------------------------------------------------------
        Section("5. Change the studio name: the next export shows it")
        Dim newName As String = "Phase6 Lens & Light Studio"
        Exec("UPDATE studio_settings SET studio_name = @v WHERE id = 1", newName)
        Dim h2 As ExportHeader = ExportHeader.Load()
        Dim p2 As String = Path.Combine(_out, "renamed_studio.pdf")
        Dim x2 As String = Path.Combine(_out, "renamed_studio.xlsx")
        ExportService.Export(pdfTable, h2, ExportFormat.Pdf, p2)
        ExportService.Export(pdfTable, h2, ExportFormat.Excel, x2)
        Check("new name in the PDF, old one gone", PdfPages(p2)(0).Contains(newName) AndAlso Not PdfPages(p2)(0).Contains(studioName))
        Using wb As New XLWorkbook(x2)
            Check("new name in the Excel header", wb.Worksheet(1).Cell(1, 1).GetString() = newName)
        End Using
        Exec("UPDATE studio_settings SET studio_name = @v WHERE id = 1", studioName)
        Check("studio name restored", ExportHeader.Load().StudioName = studioName)

        ' ---------------------------------------------------------------------------------------------
        Section("6. Locked file and unwritable folder give a friendly message")
        Using lockStream As New FileStream(x2, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            Dim msg As String = ""
            Try
                ExportService.Export(pdfTable, h2, ExportFormat.Excel, x2)
            Catch ex As Exception
                msg = ExportService.FriendlyError(ex, x2)
            End Try
            Check("file open elsewhere → 'is open in another program'", msg.Contains("is open in another program"), msg)
        End Using
        Dim msg2 As String = ""
        Try
            ExportService.Export(pdfTable, h2, ExportFormat.Excel, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "lensync_test.xlsx"))
        Catch ex As Exception
            msg2 = ExportService.FriendlyError(ex, "x.xlsx")
        End Try
        Check("folder not writable → 'can't save in that folder'", msg2.Contains("can't save in that folder"), msg2)

        ' ---------------------------------------------------------------------------------------------
        Section("7. Journal Entries: administrator exports; Staff cannot")
        Dim je As New ucJournalEntries()
        Dim jeForm As Form = Host(je)
        WaitLoaded(Function() False, Sub(h) AddHandler je.DataLoaded, h)
        Dim jTable As ExportTable = je.BuildExportTable()
        Check("admin: Export button shown", je.ExportButton.Visible)
        Check("journal table is admin-only and lists the entries", jTable.RequiresAdmin AndAlso jTable.Rows.Count = je.Entries.Count AndAlso jTable.Rows.Count > 0)
        Dim jx As String = Path.Combine(_out, je.ExportFileName() & ".xlsx")
        ExportService.Export(jTable, header, ExportFormat.Excel, jx)
        Check("admin can export Journal Entries", File.Exists(jx))
        jeForm.Close()

        LogIn(staff)
        Dim refused As String = ""
        Try
            ExportService.Export(jTable, ExportHeader.Load(), ExportFormat.Pdf, Path.Combine(_out, "staff_journal.pdf"))
        Catch ex As ActionRefusedException
            refused = ex.Message
        End Try
        Check("Staff: ExportService refuses the journal table", refused.Contains("administrator"), refused)
        Check("Staff: no file written", Not File.Exists(Path.Combine(_out, "staff_journal.pdf")))
        Dim jeStaff As New ucJournalEntries()
        Dim staffForm As Form = Host(jeStaff)
        Pump(500)
        Check("Staff: Journal Entries' Export button hidden", Not jeStaff.ExportButton.Visible)
        staffForm.Close()

        Dim sExp As New ucExpenses(Nothing, studioName)
        Dim sForm As Form = Host(sExp)
        WaitLoaded(Function() sExp.IsLoading, Sub(h) AddHandler sExp.DataLoaded, h)
        Dim sx As String = Path.Combine(_out, "staff_" & sExp.ExportFileName() & ".xlsx")
        ExportService.Export(sExp.BuildExportTable(), ExportHeader.Load(), ExportFormat.Excel, sx)
        Check("Staff can export Expenses", File.Exists(sx))
        Check("Staff: generated by staff1", ExportHeader.Load().GeneratedBy.Contains("staff1"))
        sForm.Close()
        LogIn(admin)

        ' ---------------------------------------------------------------------------------------------
        Section("8. Audit rows for exports")
        Dim rows As List(Of String) = Column($"SELECT CONCAT(action, '|', COALESCE(table_name, ''), '|', new_values) FROM audit_log WHERE id > {auditStart} AND action IN ('Export', 'Print') ORDER BY id")
        For Each r In rows
            Console.WriteLine("   " & r)
        Next
        Check("one audit row per export, with screen, format, rows and file",
              rows.Count = 2 AndAlso rows(0).StartsWith("Export|revenue_transactions|") AndAlso rows(0).Contains("""format"":""Excel""") AndAlso
              rows(0).Contains($"""rows"":{table.Rows.Count}") AndAlso rows(0).Contains(Path.GetFileName(xlsx)) AndAlso rows(1).Contains("""format"":""PDF"""))
    End Sub

#Region "Screens off-screen"

    Private Function Host(c As Control) As Form
        Dim f As New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-6000, -6000),
                                .Size = New Size(1366, 768), .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
        c.Dock = DockStyle.Fill
        f.Controls.Add(c)
        f.Show()
        Return f
    End Function

    Private Sub Pump(ms As Integer)
        Dim sw As Stopwatch = Stopwatch.StartNew()
        While sw.ElapsedMilliseconds < ms
            Application.DoEvents()
            Thread.Sleep(10)
        End While
    End Sub

    ''' <summary>Pumps messages until a load finished and nothing else loaded for 1.5 s (screens auto-refresh once).</summary>
    Private Sub WaitLoaded(isLoading As Func(Of Boolean), subscribe As Action(Of EventHandler))
        Dim count As Integer = 0
        Dim last As Long = 0
        Dim sw As Stopwatch = Stopwatch.StartNew()
        subscribe(Sub()
                      count += 1
                      last = sw.ElapsedMilliseconds
                  End Sub)
        While sw.ElapsedMilliseconds < 30000
            Application.DoEvents()
            Thread.Sleep(10)
            If count > 0 AndAlso Not isLoading() AndAlso sw.ElapsedMilliseconds - last > 1500 Then Return
        End While
        Fail("screen load timed out", "")
    End Sub

    ''' <summary>Letters and digits only: the test's text extractor drops the em dash and splits words.</summary>
    Private Function AlNum(s As String) As String
        Return Regex.Replace(s, "[^\p{L}\p{N}]", "")
    End Function

    Private Function AllText(root As Control) As List(Of String)
        Dim result As New List(Of String)
        For Each c As Control In root.Controls
            If TypeOf c Is Label AndAlso c.Text.Length > 0 Then result.Add(c.Text)
            result.AddRange(AllText(c))
        Next
        Return result
    End Function

    Private Function FindGrid(root As Control) As DataGridView
        For Each c As Control In root.Controls
            If TypeOf c Is DataGridView Then Return DirectCast(c, DataGridView)
            Dim g As DataGridView = FindGrid(c)
            If g IsNot Nothing Then Return g
        Next
        Return Nothing
    End Function

    Private Function FindFacets(root As Control) As FilterFacetsButton
        For Each c As Control In root.Controls
            If TypeOf c Is FilterFacetsButton Then Return DirectCast(c, FilterFacetsButton)
            Dim inner As FilterFacetsButton = FindFacets(c)
            If inner IsNot Nothing Then Return inner
        Next
        Return Nothing
    End Function

    Private Sub PickFacet(root As Control, title As String, index As Integer)
        FindFacets(root).Facets.First(Function(f) f.Title = title).Source.SelectedIndex = index
    End Sub

    Private Sub SavePreview(img As Image, file As String)
        ' Preview pages are metafiles: draw on white at 110 dpi.
        Dim w As Integer = CInt(img.Width / 100.0 * 110), h As Integer = CInt(img.Height / 100.0 * 110)
        If TypeOf img Is Metafile Then
            Dim mf As Metafile = DirectCast(img, Metafile)
            Dim hdr As MetafileHeader = mf.GetMetafileHeader()
            w = CInt(mf.Width / hdr.DpiX * 110) : h = CInt(mf.Height / hdr.DpiY * 110)
        End If
        Using bmp As New Bitmap(w, h)
            Using g As Graphics = Graphics.FromImage(bmp)
                g.Clear(Color.White)
                g.DrawImage(img, 0, 0, w, h)
            End Using
            bmp.Save(file, ImageFormat.Png)
        End Using
        Console.WriteLine("   saved " & file)
    End Sub

#End Region

#Region "Excel and PDF readers"

    Private Function FindRow(ws As IXLWorksheet, col As Integer, text As String) As Integer
        For r As Integer = 1 To ws.LastRowUsed().RowNumber()
            If ws.Cell(r, col).GetString() = text Then Return r
        Next
        Return -1
    End Function

    Private Function FindRowStarting(ws As IXLWorksheet, col As Integer, prefix As String, fromRow As Integer) As Integer
        For r As Integer = fromRow To ws.LastRowUsed().RowNumber()
            For c As Integer = 1 To 3
                If ws.Cell(r, c).GetString().StartsWith(prefix) Then Return r
            Next
        Next
        Return -1
    End Function

    Private Function HeaderCol(ws As IXLWorksheet, row As Integer, header As String) As Integer
        For c As Integer = 1 To ws.LastColumnUsed().ColumnNumber()
            If ws.Cell(row, c).GetString() = header Then Return c
        Next
        Return -1
    End Function

    ''' <summary>The text of each page: Tj / TJ strings mapped through each font's ToUnicode CMap.</summary>
    Private Function PdfPages(file As String) As List(Of String)
        Dim result As New List(Of String)
        Using doc As PdfDocument = PdfReader.Open(file, PdfDocumentOpenMode.Import)
            For Each page As PdfPage In doc.Pages
                Dim maps As New Dictionary(Of String, Dictionary(Of Integer, String))
                Dim fonts As PdfDictionary = page.Resources.Elements.GetDictionary("/Font")
                If fonts IsNot Nothing Then
                    For Each key As String In fonts.Elements.Keys
                        Dim fd As PdfDictionary = fonts.Elements.GetDictionary(key)
                        Dim tu As PdfDictionary = If(fd Is Nothing, Nothing, fd.Elements.GetDictionary("/ToUnicode"))
                        If tu IsNot Nothing AndAlso tu.Stream IsNot Nothing Then maps(key) = ParseCMap(Encoding.ASCII.GetString(tu.Stream.UnfilteredValue))
                    Next
                End If
                Dim sb As New StringBuilder()
                Dim font As String = ""
                Walk(ContentReader.ReadContent(page), maps, font, sb)
                result.Add(Regex.Replace(sb.ToString(), "\s+", " "))   ' positioning breaks words apart: one space
            Next
        End Using
        Return result
    End Function

    Private Sub Walk(seq As CSequence, maps As Dictionary(Of String, Dictionary(Of Integer, String)), ByRef font As String, sb As StringBuilder)
        For Each obj As CObject In seq
            Dim op As COperator = TryCast(obj, COperator)
            If op Is Nothing Then
                Dim inner As CSequence = TryCast(obj, CSequence)
                If inner IsNot Nothing Then Walk(inner, maps, font, sb)
                Continue For
            End If
            Select Case op.OpCode.Name
                Case "Tf"
                    font = CType(op.Operands(0), CName).Name
                Case "Tj", "'", """"
                    AppendString(op.Operands(op.Operands.Count - 1), maps, font, sb)
                Case "TJ"
                    For Each item As CObject In CType(op.Operands(0), CArray)
                        AppendString(item, maps, font, sb)
                    Next
                Case "ET", "Td", "TD", "T*"
                    If sb.Length > 0 AndAlso sb(sb.Length - 1) <> " "c Then sb.Append(" "c)
            End Select
        Next
    End Sub

    Private Sub AppendString(obj As CObject, maps As Dictionary(Of String, Dictionary(Of Integer, String)), font As String, sb As StringBuilder)
        Dim s As CString = TryCast(obj, CString)
        If s Is Nothing Then Return
        Dim map As Dictionary(Of Integer, String) = Nothing
        If Not maps.TryGetValue(font, map) Then
            sb.Append(s.Value)
            Return
        End If
        Dim v As String = s.Value
        For i As Integer = 0 To v.Length - 2 Step 2
            Dim code As Integer = AscW(v(i)) * 256 + AscW(v(i + 1))
            Dim text As String = Nothing
            If map.TryGetValue(code, text) Then sb.Append(text)
        Next
    End Sub

    Private Function ParseCMap(cmap As String) As Dictionary(Of Integer, String)
        Dim map As New Dictionary(Of Integer, String)
        For Each block As Match In Regex.Matches(cmap, "beginbfchar(.*?)endbfchar", RegexOptions.Singleline)
            For Each m As Match In Regex.Matches(block.Groups(1).Value, "<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>")
                map(Convert.ToInt32(m.Groups(1).Value, 16)) = HexText(m.Groups(2).Value)
            Next
        Next
        For Each block As Match In Regex.Matches(cmap, "beginbfrange(.*?)endbfrange", RegexOptions.Singleline)
            For Each m As Match In Regex.Matches(block.Groups(1).Value, "<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>")
                Dim a As Integer = Convert.ToInt32(m.Groups(1).Value, 16), b As Integer = Convert.ToInt32(m.Groups(2).Value, 16)
                Dim u As Integer = Convert.ToInt32(m.Groups(3).Value, 16)
                For c As Integer = a To b
                    map(c) = Char.ConvertFromUtf32(u + c - a)
                Next
            Next
        Next
        Return map
    End Function

    Private Function HexText(hex As String) As String
        Dim sb As New StringBuilder()
        For i As Integer = 0 To hex.Length - 4 Step 4
            sb.Append(ChrW(Convert.ToInt32(hex.Substring(i, 4), 16)))
        Next
        Return sb.ToString()
    End Function

#End Region

#Region "Helpers"

    Private Sub LogIn(u As User)
        GetType(Session).GetMethod("Start", BindingFlags.Static Or BindingFlags.NonPublic).Invoke(Nothing, New Object() {u, 0})
    End Sub

    Private Sub Section(title As String)
        Console.WriteLine()
        Console.WriteLine(title)
    End Sub

    Private Sub Check(name As String, ok As Boolean, Optional detail As String = Nothing)
        If ok Then
            _passed += 1
            Console.WriteLine("   PASS  " & name)
        Else
            Fail(name, detail)
        End If
    End Sub

    Private Sub Fail(name As String, detail As String)
        _failed += 1
        Console.WriteLine("   FAIL  " & name & If(String.IsNullOrEmpty(detail), "", "  (" & detail & ")"))
    End Sub

    Private Function Scalar(Of T)(sql As String) As T
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Dim v As Object = cmd.ExecuteScalar()
                If v Is Nothing OrElse IsDBNull(v) Then Return Nothing
                Return CType(Convert.ChangeType(v, GetType(T)), T)
            End Using
        End Using
    End Function

    Private Sub Exec(sql As String, value As Object)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                cmd.Parameters.AddWithValue("@v", value)
                cmd.ExecuteNonQuery()
            End Using
        End Using
    End Sub

    Private Function Column(sql As String) As List(Of String)
        Dim list As New List(Of String)
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Using r = cmd.ExecuteReader()
                    While r.Read()
                        list.Add(Convert.ToString(r(0)))
                    End While
                End Using
            End Using
        End Using
        Return list
    End Function

#End Region

End Module
