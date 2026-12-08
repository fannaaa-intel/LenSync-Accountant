# Opens docs\LenSync_User_Manual.docx in Word (needs Microsoft Word), fills in the table of contents and the
# page numbers, saves it, and optionally exports a PDF.
#   powershell -ExecutionPolicy Bypass -File tools\manual\finish.ps1 [-Pdf <path>]
param([string]$Pdf)

$docx = Join-Path $PSScriptRoot '..\..\docs\LenSync_User_Manual.docx' | Resolve-Path
$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
try {
    $doc = $word.Documents.Open($docx.Path, $false, $false)
    foreach ($toc in $doc.TablesOfContents) { $toc.Update() }
    $doc.Fields.Update() | Out-Null
    $doc.Save()
    if ($Pdf) { $doc.ExportAsFixedFormat($Pdf, 17) }   # 17 = wdExportFormatPDF
    $doc.Close($false)
    "updated $($docx.Path)"
    if ($Pdf) { "pdf $Pdf" }
} finally {
    $word.Quit()
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($word)
}
