Imports System.Drawing.Printing
Imports System.IO

''' <summary>
''' The user side of exports and printing, the same on every screen: save dialog with a default name
''' ("Income_2026-12-01_to_2026-12-07.xlsx"), the file written off the UI thread behind frmBusy, then
''' "Open file / Open folder", or a message the user can act on (file open in Excel, folder not
''' writable). Print opens a print preview first; its Print button asks for the printer. Each export and
''' each print run writes one audit_log row (ExportService.LogExport). Screens build the ExportTable.
''' </summary>
Public NotInheritable Class ExportUi

    Private Sub New()
    End Sub

    Private Shared _lastFolder As String

    ''' <summary>The folder the save dialog opens in: the last one used, else Documents.</summary>
    Public Shared ReadOnly Property StartFolder As String
        Get
            If Not String.IsNullOrEmpty(_lastFolder) AndAlso Directory.Exists(_lastFolder) Then Return _lastFolder
            Return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        End Get
    End Property

    ''' <summary>Export to Excel or PDF: save dialog, write off the UI thread, offer to open it.</summary>
    Public Shared Sub Export(owner As Control, table As ExportTable, format As ExportFormat, defaultName As String)
        Dim form As Form = owner?.FindForm()
        If Not CheckAllowed(form, table) Then Return
        Dim kindText As String = If(format = ExportFormat.Excel, "Excel", "PDF")
        Dim path As String
        Using dlg As New SaveFileDialog With {
            .Title = $"Export {table.Title} to {kindText}",
            .Filter = If(format = ExportFormat.Excel, "Excel workbook (*.xlsx)|*.xlsx", "PDF document (*.pdf)|*.pdf"),
            .DefaultExt = ExportService.Extension(format).TrimStart("."c),
            .AddExtension = True,
            .OverwritePrompt = True,
            .FileName = ExportService.SafeFileName(defaultName) & ExportService.Extension(format),
            .InitialDirectory = StartFolder}
            If dlg.ShowDialog(form) <> DialogResult.OK Then Return
            path = dlg.FileName
        End Using
        _lastFolder = IO.Path.GetDirectoryName(path)

        Dim failure As Exception = frmBusy.Run(form, $"Exporting to {kindText}…",
            Sub()
                Dim header As ExportHeader = ExportHeader.Load()
                ExportService.Export(table, header, format, path)
                LogQuietly(table, ExportService.ActionExport, kindText, IO.Path.GetFileName(path))
            End Sub)
        If failure IsNot Nothing Then
            AppLog.Error($"Export of {table.ScreenName} to {path} failed.", failure)
            Dim message As String = ExportService.FriendlyError(failure, path)
            If TypeOf failure Is ActionRefusedException Then
                frmMessage.ShowWarning(form, "Export", message)
            Else
                frmMessage.ShowError(form, "Export failed", message)
            End If
            Return
        End If

        Dim choice As DialogResult = frmMessage.Choose(form, MessageKind.Success, "Export finished",
            $"Saved {Formatters.Count(table.Rows.Count, "row", "rows")} to {IO.Path.GetFileName(path)}" & Environment.NewLine &
            $"in {IO.Path.GetDirectoryName(path)}",
            "Open file", "Open folder", "Close")
        Try
            If choice = DialogResult.OK Then
                Process.Start(New ProcessStartInfo(path) With {.UseShellExecute = True})
            ElseIf choice = DialogResult.Yes Then
                Process.Start("explorer.exe", "/select,""" & path & """")
            End If
        Catch ex As Exception
            AppLog.Warn("Opening the export failed: " & ex.Message)
            frmMessage.ShowWarning(form, "Open file",
                "The file was saved, but Windows couldn't open it" &
                If(format = ExportFormat.Excel, " (is Excel installed?)", " (is a PDF viewer installed?)") & ". It is in " & IO.Path.GetDirectoryName(path) & ".")
        End Try
    End Sub

    ''' <summary>
    ''' Print preview of the table (studio header, footer); Print in the preview asks for the printer. With
    ''' preview:=False the printer dialog opens straight away (Financial Reports has separate Preview and Print).
    ''' </summary>
    Public Shared Sub Print(owner As Control, table As ExportTable, Optional preview As Boolean = True)
        Dim form As Form = owner?.FindForm()
        If Not CheckAllowed(form, table) Then Return
        If PrinterSettings.InstalledPrinters.Count = 0 Then
            frmMessage.ShowWarning(form, "Print", "No printer is set up in Windows. Add one in Settings › Printers & scanners, or export to PDF instead.")
            Return
        End If
        Dim header As ExportHeader = Nothing
        Dim failure As Exception = frmBusy.Run(form, "Preparing the print preview…", Sub() header = ExportHeader.Load())
        If failure IsNot Nothing Then
            AppLog.Error("Print preview failed.", failure)
            frmMessage.ShowError(form, "Print", "The studio details could not be read: " & failure.Message)
            Return
        End If
        Try
            Using doc As New ExportPrintDocument(table, header)
                AddHandler doc.Printed, Sub(pages) LogQuietly(table, ExportService.ActionPrint, "Printer", doc.PrinterSettings.PrinterName & $" ({pages} pages)")
                If preview Then
                    Using dlg As PrintPreviewDialog = CreatePreview(doc, table, form)
                        dlg.ShowDialog(form)
                    End Using
                Else
                    Using pd As New PrintDialog With {.Document = doc, .UseEXDialog = True, .AllowSomePages = False, .AllowSelection = False}
                        If pd.ShowDialog(form) = DialogResult.OK Then doc.Print()
                    End Using
                End If
            End Using
        Catch ex As InvalidPrinterException
            AppLog.Error("Print failed.", ex)
            frmMessage.ShowWarning(form, "Print", "The printer isn't available. Check that it is on and set up in Windows, or export to PDF instead.")
        Catch ex As Exception
            AppLog.Error("Print failed.", ex)
            frmMessage.ShowError(form, "Print failed", "The list could not be printed: " & ex.Message)
        End Try
    End Sub

    ''' <summary>The preview window; its Print button is replaced by "Print…" that asks for the printer first.</summary>
    Public Shared Function CreatePreview(doc As ExportPrintDocument, table As ExportTable, owner As Form) As PrintPreviewDialog
        Dim dlg As New PrintPreviewDialog With {
            .Document = doc, .UseAntiAlias = True, .ShowIcon = False, .Text = "Print preview — " & table.Title,
            .StartPosition = FormStartPosition.CenterParent}
        Dim area As Rectangle = Screen.FromControl(If(CType(owner, Control), dlg)).WorkingArea
        dlg.Size = New Size(CInt(area.Width * 0.86), CInt(area.Height * 0.9))
        dlg.PrintPreviewControl.Zoom = 1.0
        Dim bar As ToolStrip = dlg.Controls.OfType(Of ToolStrip)().FirstOrDefault()
        If bar IsNot Nothing AndAlso bar.Items.Count > 0 Then
            Dim original As ToolStripItem = bar.Items(0)
            original.Visible = False
            Dim printItem As New ToolStripButton("Print…", original.Image) With {
                .DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, .ToolTipText = "Choose a printer and print"}
            AddHandler printItem.Click,
                Sub()
                    Using pd As New PrintDialog With {.Document = doc, .UseEXDialog = True, .AllowSomePages = False, .AllowSelection = False}
                        If pd.ShowDialog(dlg) = DialogResult.OK Then
                            doc.Print()
                            dlg.Close()
                        End If
                    End Using
                End Sub
            bar.Items.Insert(0, printItem)
        End If
        Return dlg
    End Function

    Private Shared Function CheckAllowed(form As Form, table As ExportTable) As Boolean
        Try
            ExportService.CheckAllowed(table)
            Return True
        Catch ex As ActionRefusedException
            frmMessage.ShowWarning(form, table.Title, ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>The audit row must not turn a saved file into an error: log the failure instead.</summary>
    Private Shared Sub LogQuietly(table As ExportTable, action As String, formatText As String, fileName As String)
        Try
            ExportService.LogExport(table, action, formatText, fileName)
        Catch ex As Exception
            AppLog.Error($"Audit row for {action} of {table.ScreenName} could not be written.", ex)
        End Try
    End Sub

End Class
