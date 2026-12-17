Imports System.Drawing.Imaging
Imports System.IO

''' <summary>File formats ExportService writes.</summary>
Public Enum ExportFormat
    Excel
    Pdf
End Enum

''' <summary>How a column's values are written: amounts and dates stay numbers / dates in Excel.</summary>
Public Enum ExportColumnKind
    Text
    ''' <summary>Pesos, ₱#,##0.00. Totals rows sum these.</summary>
    Amount
    ''' <summary>Other numbers (counts, quantities).</summary>
    Number
    [Date]
    ''' <summary>A fraction shown as a percentage with one decimal (0.253 → 25.3%); Excel format 0.0%.</summary>
    Percent
End Enum

''' <summary>How a row is marked, the same way the screens tint their grid rows.</summary>
Public Enum ExportRowMark
    None
    ''' <summary>Gold: imported / entered but not approved yet (not in any total).</summary>
    Unverified
    ''' <summary>Red tint: flagged as a likely duplicate.</summary>
    Duplicate
    ''' <summary>Grey text: resolved, deleted or void.</summary>
    Inactive
    ''' <summary>Statements: a section heading ("Revenue"), bold navy.</summary>
    Section
    ''' <summary>Statements: a subtotal ("Total Revenue", "Gross Profit"), bold with a line above.</summary>
    Subtotal
    ''' <summary>Statements: the bottom line ("Net Income"), bold with a line above and a double line below.</summary>
    GrandTotal
End Enum

''' <summary>One column of an export.</summary>
Public Class ExportColumn
    Public Property Header As String = ""
    Public Property Kind As ExportColumnKind = ExportColumnKind.Text
    ''' <summary>Relative width (the grid column's width in pixels works well).</summary>
    Public Property Weight As Single = 100
    ''' <summary>Display format for dates and numbers (.NET format string, e.g. "MMM d, yyyy").</summary>
    Public Property Format As String = ""
    Public Property RightAlign As Boolean
    ''' <summary>DataTable column name (FromDataTable only).</summary>
    Public Property DataField As String = ""
    ''' <summary>
    ''' Amount columns: negatives as (₱1,234.00) in red (statements, REPORT_RULES.md §5) instead of −₱1,234.00.
    ''' Excel format ₱#,##0.00;[Red](₱#,##0.00). Percent columns likewise: (12.5%), Excel 0.0%;[Red](0.0%).
    ''' </summary>
    Public Property NegativeInParens As Boolean

    Public Sub New()
    End Sub

    Public Sub New(header As String, kind As ExportColumnKind, Optional dataField As String = "", Optional weight As Single = 100)
        Me.Header = header
        Me.Kind = kind
        Me.DataField = dataField
        Me.Weight = weight
        Me.RightAlign = kind = ExportColumnKind.Amount OrElse kind = ExportColumnKind.Number OrElse kind = ExportColumnKind.Percent
    End Sub

    ''' <summary>True when this value is drawn in red: a negative amount or percentage in a NegativeInParens column.</summary>
    Public Function IsRedNegative(value As Object) As Boolean
        Return NegativeInParens AndAlso (Kind = ExportColumnKind.Amount OrElse Kind = ExportColumnKind.Percent) AndAlso TypeOf value Is Decimal AndAlso CDec(value) < 0D
    End Function
End Class

''' <summary>
''' One data row. Values line up with ExportTable.Columns: Decimal for amounts, Date for dates, String
''' for text. A String in an amount or date column (e.g. "— not paid") is written as text.
''' </summary>
Public Class ExportRow
    Public Property Values As Object()
    Public Property Mark As ExportRowMark = ExportRowMark.None
    ''' <summary>Indent of the first column, in steps (statements: 1 = a line in a section, 2 = a sub-line).</summary>
    Public Property Indent As Integer
End Class

''' <summary>
''' What to export: the rows exactly as the screen shows them (tab, filters, search, sort, visible
''' columns), plus the lines that say which filters were in use, the screen's summary figures and a
''' totals row. Built on the UI thread (ExportService.FromGrid / FromDataTable); written on any thread.
''' </summary>
Public Class ExportTable
    ''' <summary>Report title, e.g. "Income Monitoring".</summary>
    Public Property Title As String = ""
    ''' <summary>Screen name for the audit log and the Excel sheet name, e.g. "Income".</summary>
    Public Property ScreenName As String = ""
    ''' <summary>The table the rows come from (audit_log.table_name), e.g. revenue_transactions.</summary>
    Public Property SourceTable As String = ""
    ''' <summary>The record the export is of (audit_log.record_id), e.g. the report_history id of a saved report.</summary>
    Public Property SourceRecordId As Integer?
    ''' <summary>Print on portrait paper when the columns fit (statements). Lists print landscape.</summary>
    Public Property PreferPortrait As Boolean
    ''' <summary>Only an administrator may export or print it (Journal Entries, Financial Reports).</summary>
    Public Property RequiresAdmin As Boolean
    Public ReadOnly Property Columns As New List(Of ExportColumn)
    Public ReadOnly Property Rows As New List(Of ExportRow)
    ''' <summary>"Period: …", "Tab: …", "Filters: …", "Search: …", "Sorted by …".</summary>
    Public ReadOnly Property FilterLines As New List(Of String)
    ''' <summary>The screen's summary figures, label → value text, in screen order.</summary>
    Public ReadOnly Property Summary As New List(Of KeyValuePair(Of String, String))
    ''' <summary>Totals row values by column index (amount columns). Empty = no totals row.</summary>
    Public ReadOnly Property Totals As New Dictionary(Of Integer, Decimal)
    Public Property TotalsLabel As String = "Total"
    ''' <summary>Explains the row marks, e.g. "Gold rows: pending …". Empty = none.</summary>
    Public Property Legend As String = ""
    ''' <summary>A picture after the table (Revenue vs Expenses: its chart), PNG bytes, or Nothing.</summary>
    Public Property ChartPng As Byte()
    ''' <summary>A second table after this one: its own sheet in Excel, a new page in PDF and print. Nothing = none.</summary>
    Public Property Detail As ExportTable

    ''' <summary>Rows of this table and its Detail.</summary>
    Public ReadOnly Property TotalRows As Integer
        Get
            Return Rows.Count + If(Detail Is Nothing, 0, Detail.Rows.Count)
        End Get
    End Property

    Public Function ColumnIndex(header As String) As Integer
        Return Columns.FindIndex(Function(c) String.Equals(c.Header, header, StringComparison.OrdinalIgnoreCase))
    End Function

    Public Sub AddSummary(label As String, value As String)
        Summary.Add(New KeyValuePair(Of String, String)(label, value))
    End Sub

    ''' <summary>Sets a totals value by column header; ignored when that column isn't exported (hidden).</summary>
    Public Sub SetTotal(header As String, value As Decimal)
        Dim i As Integer = ColumnIndex(header)
        If i >= 0 Then Totals(i) = value
    End Sub

    ''' <summary>Sum of an amount column over the rows (text placeholders count as 0).</summary>
    Public Function SumColumn(index As Integer) As Decimal
        Dim sum As Decimal = 0D
        For Each r In Rows
            If index < r.Values.Length AndAlso TypeOf r.Values(index) Is Decimal Then sum += CDec(r.Values(index))
        Next
        Return sum
    End Function

    ''' <summary>Characters of room one ExportRow.Indent step takes.</summary>
    Public Const IndentChars As Integer = 4

    ''' <summary>Longest text a column gets room for before it wraps (characters).</summary>
    Public Const MaxColumnChars As Integer = 34

    ''' <summary>
    ''' Column widths for paper, in characters: the header or the longest value (90th percentile, at most
    ''' MaxColumnChars for text, so long names wrap instead of squeezing the other columns). PDF and print
    ''' share it.
    ''' </summary>
    Public Function ContentWidths() As Single()
        Dim widths(Columns.Count - 1) As Single
        For i As Integer = 0 To Columns.Count - 1
            Dim c As ExportColumn = Columns(i)
            Dim col As Integer = i
            Dim lengths As List(Of Integer) = Rows.Select(Function(r) If(col < r.Values.Length, ExportService.DisplayText(r.Values(col), c).Length, 0) +
                                                                    If(col = 0, r.Indent * IndentChars, 0)).ToList()
            If Totals.ContainsKey(i) Then lengths.Add(ExportService.DisplayText(Totals(i), c).Length)
            lengths.Sort()
            Dim content As Integer = 0
            If lengths.Count > 0 Then
                content = If(c.Kind = ExportColumnKind.Text, lengths(Math.Min(lengths.Count - 1, CInt(Math.Floor(lengths.Count * 0.9)))), lengths.Last())
            End If
            If c.Kind = ExportColumnKind.Text Then content = Math.Min(content, MaxColumnChars)
            ' Longest header word must fit on one line; bold header text is a bit wider.
            Dim headerWord As Integer = c.Header.Split(" "c).Max(Function(w) w.Length)
            ' Right-aligned figures get one more character so they don't touch the next column's text.
            widths(i) = Math.Max(Math.Max(content, headerWord * 1.15F), Math.Min(c.Header.Length * 1.1F, 14)) + If(c.RightAlign, 3.5F, 2.5F)
        Next
        Return widths
    End Function

    ''' <summary>
    ''' Column widths that fill <paramref name="available"/> (any unit; <paramref name="charUnit"/> = one
    ''' character at 8 pt in that unit). Dates, amounts and numbers keep the room their content needs so
    ''' they never wrap; text columns share what is left over or give up what is missing. Only when even
    ''' that would crush the text are all columns scaled together. PDF and print share it.
    ''' </summary>
    Public Function FitWidths(available As Single, charUnit As Single) As Single()
        Dim need As Single() = ContentWidths().Select(Function(w) w * charUnit).ToArray()
        Dim isText As Boolean() = Columns.Select(Function(c) c.Kind = ExportColumnKind.Text).ToArray()
        Dim textNeed As Single = Enumerable.Range(0, need.Length).Where(Function(i) isText(i)).Sum(Function(i) need(i))
        Dim fixedNeed As Single = need.Sum() - textNeed
        Dim textRoom As Single = available - fixedNeed
        If textNeed > 0 AndAlso textRoom >= textNeed * 0.45F Then
            ' Shrink (or grow) the text columns together, but never below their longest header word.
            Dim floor As Single() = Columns.Select(Function(c) (c.Header.Split(" "c).Max(Function(w) w.Length) * 1.15F + 2.5F) * charUnit).ToArray()
            Dim result As Single() = CType(need.Clone(), Single())
            Dim pinned(need.Length - 1) As Boolean
            For pass As Integer = 1 To need.Length
                Dim freeNeed As Single = 0, room As Single = textRoom
                For i As Integer = 0 To need.Length - 1
                    If Not isText(i) Then Continue For
                    If pinned(i) Then room -= floor(i) Else freeNeed += need(i)
                Next
                If freeNeed <= 0 Then Exit For
                Dim f As Single = room / freeNeed
                Dim changed As Boolean = False
                For i As Integer = 0 To need.Length - 1
                    If Not isText(i) Then Continue For
                    If pinned(i) Then
                        result(i) = floor(i)
                    ElseIf need(i) * f < floor(i) Then
                        pinned(i) = True
                        changed = True
                    Else
                        result(i) = need(i) * f
                    End If
                Next
                If Not changed Then Return result
            Next
        End If
        Dim total As Single = need.Sum()
        Return need.Select(Function(w) If(total <= 0, 0.0F, available * w / total)).ToArray()
    End Function

    ''' <summary>True when the columns don't fit a portrait page at 8 pt (PDF and print go landscape).</summary>
    Public Function NeedsLandscape() As Boolean
        If Detail IsNot Nothing AndAlso Detail.NeedsLandscape() Then Return True
        Return Columns.Count > 6 OrElse ContentWidths().Sum() * 4.3F > 540
    End Function
End Class

''' <summary>
''' The studio header on every export and printout: the studio's own details from studio_settings
''' (never hard-coded) and who generated the file, when.
''' </summary>
Public Class ExportHeader
    Public Property StudioName As String = ""
    Public Property Address As String = ""
    Public Property Contact As String = ""
    ''' <summary>Logo as PNG bytes, or Nothing.</summary>
    Public Property LogoPng As Byte()
    Public Property GeneratedBy As String = ""
    Public Property GeneratedAt As DateTime = DateTime.Now

    Public ReadOnly Property GeneratedText As String
        Get
            Return "Generated by " & GeneratedBy & " on " & Formatters.StudioDateTime(GeneratedAt)
        End Get
    End Property

    ''' <summary>Reads studio_settings and the logged-in user (call off the UI thread: it queries the database).</summary>
    Public Shared Function Load() As ExportHeader
        Dim s As StudioSettings = AuthService.GetSettingsOrDefaults()
        Formatters.ApplyStudioFormats(s.DateFormat, s.TimeFormat)   ' the latest Settings > General formats
        Dim h As New ExportHeader With {
            .StudioName = If(s.StudioName, "").Trim(),
            .Address = If(s.Address, "").Trim(),
            .GeneratedAt = DateTime.Now}
        Dim contact As New List(Of String)
        If Not String.IsNullOrWhiteSpace(s.ContactNo) Then contact.Add(s.ContactNo.Trim())
        If Not String.IsNullOrWhiteSpace(s.Email) Then contact.Add(s.Email.Trim())
        h.Contact = String.Join("  ·  ", contact)
        If s.Logo IsNot Nothing Then
            Try
                Using ms As New MemoryStream()
                    s.Logo.Save(ms, ImageFormat.Png)
                    h.LogoPng = ms.ToArray()
                End Using
            Catch ex As Exception
                AppLog.Warn("The studio logo could not be added to the export: " & ex.Message)
            Finally
                s.Logo.Dispose()
            End Try
        End If
        If h.LogoPng Is Nothing Then
            ' No studio logo: exports and printouts carry the LenSync brand mark instead. Read the embedded bytes
            ' (not the shared AppInfo.Logo image, which the UI thread may be painting while this runs off it).
            Try
                Using res = Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("LenSyncAccounting.lensync-logo.png")
                    If res IsNot Nothing Then
                        Using ms As New MemoryStream()
                            res.CopyTo(ms)
                            h.LogoPng = ms.ToArray()
                        End Using
                    End If
                End Using
            Catch ex As Exception
                AppLog.Warn("The LenSync logo could not be added to the export: " & ex.Message)
            End Try
        End If
        If Session.IsLoggedIn Then
            Dim u As User = Session.CurrentUser
            h.GeneratedBy = If(String.IsNullOrWhiteSpace(u.FullName), u.Username, u.FullName & " (" & u.Username & ")")
        Else
            h.GeneratedBy = Environment.UserName
        End If
        Return h
    End Function
End Class
