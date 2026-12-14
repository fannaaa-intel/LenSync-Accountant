# Phase 4, 5, 6, 7, 7.5, 8, 9 + Accounting goals tests: for each suite (Phase4Tests.vb … Phase9Tests.vb, GoalsTests.vb) rebuilds the TEST database from
# the newest database\full_install folder's schema.sql + seed.sql (database name swapped) and runs the suite against it; at the end rebuilds
# it again so it is left in the seeded state (-Keep skips that). -Only Phase5Tests runs one suite.
# Phases 6 and 7 write their sample .xlsx / .pdf / print-preview files to tools\samples (git-ignored).
# Phase 9 also creates and drops lensync_accounting_restore_test (restore check). The dev database
# (lensync_accounting_db) is never touched.
# Phase 10 loads seed.sql with the MySQL session clock pinned (SET timestamp, see $PinnedSeed): the seed's dates
# are relative to CURDATE(), so pinning makes the sample data the same on every run and lets Phase10Tests check
# hand-computed totals (docs/TESTS_PHASE10.md).
# Usage:  powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1 [-Database name] [-Only suite] [-NoBuild] [-Keep]
param(
    [string]$Database = 'lensync_accounting_test',
    [string[]]$Only = @('Phase4Tests', 'Phase5Tests', 'Phase6Tests', 'Phase7Tests', 'Phase75Tests', 'Phase8Tests', 'Phase9Tests', 'GoalsTests', 'Phase10Tests', 'Phase11Tests'),
    [switch]$NoBuild,
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })   # -File passes "a,b" as one string
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$bin = Join-Path $here 'bin'
$msbuild = if ($env:MSBUILD) { $env:MSBUILD } else { 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe' }
$vbc = Join-Path (Split-Path $msbuild) 'Roslyn\vbc.exe'
# ClosedXML and PDFsharp are .NET Standard 2.0 libraries: the Phase 6 and 7 suites compile against this facade.
$netstandard = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\Facades\netstandard.dll'
$env:LENSYNC_SAMPLES = Join-Path $repo 'tools\samples'
$mysql = if ($env:MYSQL) { $env:MYSQL } else { 'C:\xampp\mysql\bin\mysql.exe' }

if ($Database -notmatch '_test$') { throw "The tests change data: use a *_test database, not '$Database'." }

# Suites whose seed is loaded as if it were run at this moment (session clock pinned).
$PinnedSeed = @{ 'Phase10Tests' = '2026-12-08 09:00:00' }

# schema.sql + seed.sql live in the newest date folder (yyyy-MM-dd) of database\full_install (see database\README.md).
$install = Get-ChildItem (Join-Path $repo 'database\full_install') -Directory |
    Where-Object { $_.Name -match '^\d{4}-\d{2}-\d{2}$' } | Sort-Object Name | Select-Object -Last 1
if (-not $install) { throw 'no date folder found in database\full_install' }

function Reset-TestDatabase([string]$Pin) {
    $tmp = Join-Path $bin 'sql'
    New-Item -ItemType Directory -Force $tmp | Out-Null
    $utf8 = New-Object Text.UTF8Encoding $false
    foreach ($f in 'schema.sql', 'seed.sql') {
        $text = [IO.File]::ReadAllText((Join-Path $install.FullName $f), $utf8) -replace 'lensync_accounting_db', $Database
        if ($Pin -and $f -eq 'seed.sql') { $text = "SET timestamp = UNIX_TIMESTAMP('$Pin');`n" + $text }
        [IO.File]::WriteAllText((Join-Path $tmp $f), $text, $utf8)
        & $mysql -uroot --default-character-set=utf8mb4 -e ("source " + (Join-Path $tmp $f).Replace('\', '/'))
        if ($LASTEXITCODE -ne 0) { throw "loading $f into $Database failed" }
    }
    "test database $Database rebuilt from schema.sql + seed.sql" + $(if ($Pin) { " (seed dated $Pin)" } else { '' })
}

if (-not $NoBuild) {
    & $msbuild (Join-Path $repo 'LenSyncAccounting.sln') /t:Build /p:Configuration=Debug /nologo /v:minimal | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }
}
if (Test-Path $bin) { Remove-Item $bin -Recurse -Force -Confirm:$false }
New-Item -ItemType Directory -Force $bin | Out-Null
Get-ChildItem (Join-Path $repo 'LenSyncAccounting\bin\Debug') -File |
    Where-Object { $_.Name -ne 'smtp.secret.config' } |
    Copy-Item -Destination $bin
$config = Get-Content (Join-Path $bin 'LenSyncAccounting.exe.config') -Raw
$testConfig = $config -replace 'Database=[^;"]+', "Database=$Database"
if ($testConfig -notmatch "Database=$Database;") { throw 'could not point the test config at the test database' }
$total = 0
foreach ($suite in $Only) {
    [IO.File]::WriteAllText((Join-Path $bin "$suite.exe.config"), $testConfig, (New-Object Text.UTF8Encoding $false))
    & $vbc /nologo /target:exe /optionstrict- /out:"$bin\$suite.exe" /r:"$bin\LenSyncAccounting.exe" /r:"$bin\MySql.Data.dll" `
        /r:System.Data.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Windows.Forms.DataVisualization.dll /r:System.Configuration.dll /r:System.Runtime.Serialization.dll `
        /r:System.Security.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
        /r:"$bin\ClosedXML.dll" /r:"$bin\DocumentFormat.OpenXml.dll" /r:"$bin\DocumentFormat.OpenXml.Framework.dll" `
        /r:"$bin\PdfSharp.dll" /r:"$bin\PdfSharp.Shared.dll" /r:"$bin\BCrypt-Net-Next.dll" /r:"$netstandard" `
        (Join-Path $here "$suite.vb") | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$suite compile failed" }
}
foreach ($suite in $Only) {
    ""
    "==== $suite ===="
    Reset-TestDatabase $PinnedSeed[$suite]
    & (Join-Path $bin "$suite.exe")
    if ($LASTEXITCODE -ne 0) { "$suite`: $LASTEXITCODE failure(s)" }
    $total += $LASTEXITCODE
}
if (-not $Keep) { Reset-TestDatabase }
if ($total -ne 0) { throw "$total test(s) failed" }
