Imports System.Configuration
Imports System.IO

''' <summary>
''' Receipts and proofs of payment attached to operating expenses. The picked file is checked (JPG, PNG or
''' PDF, up to 10 MB, and its first bytes must really be that kind of file), then COPIED into the attachments
''' folder; only the path relative to that folder is saved in expense_transactions.attachment_path
''' (e.g. "receipts/2026-12/EXP-000049-3f9a1c2e.pdf"), so the folder can move with a backup.
''' Folder: appSettings "AttachmentsFolder" in LenSyncAccounting.exe.config when set, otherwise
''' %ProgramData%\LenSync\Attachments (shared by every Windows user of this PC).
''' </summary>
Public NotInheritable Class AttachmentService

    Private Sub New()
    End Sub

    Public Const MaxBytes As Long = 10L * 1024L * 1024L
    Public Const MaxSizeText As String = "10 MB"
    Public Const DialogFilter As String = "Receipt (JPG, PNG or PDF)|*.jpg;*.jpeg;*.png;*.pdf"
    Private Const SubFolder As String = "receipts"

    Private Shared ReadOnly Allowed As String() = {".jpg", ".jpeg", ".png", ".pdf"}
    Private Shared _root As String

    ''' <summary>The attachments folder (created when the first file is stored). Settable for tests.</summary>
    Public Shared Property Root As String
        Get
            If String.IsNullOrEmpty(_root) Then
                Dim configured As String = ConfigurationManager.AppSettings("AttachmentsFolder")
                If Not String.IsNullOrWhiteSpace(configured) Then
                    _root = If(Path.IsPathRooted(configured), configured,
                               Path.Combine(AppDomain.CurrentDomain.BaseDirectory, configured))
                Else
                    _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                                         AppInfo.ProductName, "Attachments")
                End If
            End If
            Return _root
        End Get
        Set(value As String)
            _root = value
        End Set
    End Property

    ''' <summary>Why the file can't be attached (written for the user), or Nothing when it is fine.</summary>
    Public Shared Function Problem(sourcePath As String) As String
        If String.IsNullOrWhiteSpace(sourcePath) OrElse Not File.Exists(sourcePath) Then Return "The selected file no longer exists."
        Dim ext As String = Path.GetExtension(sourcePath).ToLowerInvariant()
        If Not Allowed.Contains(ext) Then Return "Attach a JPG, PNG or PDF file (photo or scan of the receipt)."
        Dim size As Long = New FileInfo(sourcePath).Length
        If size = 0 Then Return "The selected file is empty."
        If size > MaxBytes Then
            Return $"The file is {SizeText(size)}; receipts can be up to {MaxSizeText}. Take a smaller photo or scan."
        End If
        If Not SignatureMatches(sourcePath, ext) Then
            Return $"The file doesn't look like a real {ext.TrimStart("."c).ToUpperInvariant()} file. Open it to check, then save it again as JPG, PNG or PDF."
        End If
        Return Nothing
    End Function

    ''' <summary>"245 KB", "3.4 MB".</summary>
    Public Shared Function SizeText(bytes As Long) As String
        If bytes < 1024L * 1024L Then Return Math.Max(1L, CLng(Math.Ceiling(bytes / 1024.0))).ToString("#,##0", Formatters.Culture) & " KB"
        Return (bytes / 1024.0 / 1024.0).ToString("0.0", Formatters.Culture) & " MB"
    End Function

    ''' <summary>The file starts with the bytes its type must start with (JPEG FF D8 FF, PNG 89 50 4E 47, PDF %PDF).</summary>
    Private Shared Function SignatureMatches(file As String, ext As String) As Boolean
        Dim expected As Byte()
        Select Case ext
            Case ".png" : expected = {&H89, &H50, &H4E, &H47, &HD, &HA, &H1A, &HA}
            Case ".pdf" : expected = {&H25, &H50, &H44, &H46}
            Case Else : expected = {&HFF, &HD8, &HFF}
        End Select
        Dim head(expected.Length - 1) As Byte
        Using fs As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
            If fs.Read(head, 0, head.Length) <> head.Length Then Return False
        End Using
        Return head.SequenceEqual(expected)
    End Function

    ''' <summary>
    ''' Copies a checked file into the attachments folder, named after the record; returns the RELATIVE path
    ''' to save. Throws ExpenseActionException when the file isn't acceptable.
    ''' </summary>
    Public Shared Function Store(sourcePath As String, transactionNo As String) As String
        Dim why As String = Problem(sourcePath)
        If why IsNot Nothing Then Throw New ExpenseActionException(why)
        Dim ext As String = Path.GetExtension(sourcePath).ToLowerInvariant()
        If ext = ".jpeg" Then ext = ".jpg"
        Dim month As String = Date.Today.ToString("yyyy-MM", Globalization.CultureInfo.InvariantCulture)
        Dim safeNo As String = New String(If(transactionNo, "EXP").Where(Function(c) Char.IsLetterOrDigit(c) OrElse c = "-"c).ToArray())
        Dim name As String = $"{safeNo}-{Guid.NewGuid().ToString("N").Substring(0, 8)}{ext}"
        Dim relative As String = SubFolder & "/" & month & "/" & name
        Dim target As String = FullPath(relative)
        Directory.CreateDirectory(Path.GetDirectoryName(target))
        File.Copy(sourcePath, target, overwrite:=False)
        Return relative
    End Function

    ''' <summary>
    ''' Full path of a saved relative path. Refuses anything that would point outside the attachments folder
    ''' (a tampered "..\..\" value), returning Nothing.
    ''' </summary>
    Public Shared Function FullPath(relative As String) As String
        If String.IsNullOrWhiteSpace(relative) Then Return Nothing
        Dim rootFull As String = Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
        Dim combined As String = Path.GetFullPath(Path.Combine(rootFull, relative.Replace("/"c, Path.DirectorySeparatorChar)))
        If Not combined.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) Then Return Nothing
        Return combined
    End Function

    ''' <summary>True when the saved attachment's file is still there.</summary>
    Public Shared Function Exists(relative As String) As Boolean
        Dim full As String = FullPath(relative)
        Return full IsNot Nothing AndAlso File.Exists(full)
    End Function

    ''' <summary>Removes a stored copy (used when saving the record failed after the copy). Never throws.</summary>
    Public Shared Sub TryDelete(relative As String)
        Try
            Dim full As String = FullPath(relative)
            If full IsNot Nothing AndAlso File.Exists(full) Then File.Delete(full)
        Catch ex As Exception
            AppLog.Warn("Could not remove attachment copy " & relative & ": " & ex.Message)
        End Try
    End Sub

End Class
