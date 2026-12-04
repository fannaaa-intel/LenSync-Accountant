# Phase 4 tests: rebuilds the TEST database from database\schema.sql + seed.sql (database name swapped),
# runs Phase4Tests.vb against it, then rebuilds it again so it is left in the seeded state (-Keep skips that).
# The dev database (lensync_accounting_db) is never touched.
# Usage:  powershell -ExecutionPolicy Bypass -File tools\tests\run.ps1 [-Database name] [-NoBuild] [-Keep]
param(
    [string]$Database = 'lensync_accounting_test',
    [switch]$NoBuild,
    [switch]$Keep
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$bin = Join-Path $here 'bin'
$msbuild = if ($env:MSBUILD) { $env:MSBUILD } else { 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe' }
$vbc = Join-Path (Split-Path $msbuild) 'Roslyn\vbc.exe'
$mysql = if ($env:MYSQL) { $env:MYSQL } else { 'C:\xampp\mysql\bin\mysql.exe' }

if ($Database -notmatch '_test$') { throw "The tests change data: use a *_test database, not '$Database'." }

function Reset-TestDatabase {
    $tmp = Join-Path $bin 'sql'
    New-Item -ItemType Directory -Force $tmp | Out-Null
    $utf8 = New-Object Text.UTF8Encoding $false
    foreach ($f in 'schema.sql', 'seed.sql') {
        $text = [IO.File]::ReadAllText((Join-Path $repo "database\$f"), $utf8) -replace 'lensync_accounting_db', $Database
        [IO.File]::WriteAllText((Join-Path $tmp $f), $text, $utf8)
        & $mysql -uroot --default-character-set=utf8mb4 -e ("source " + (Join-Path $tmp $f).Replace('\', '/'))
        if ($LASTEXITCODE -ne 0) { throw "loading $f into $Database failed" }
    }
    "test database $Database rebuilt from schema.sql + seed.sql"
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
[IO.File]::WriteAllText((Join-Path $bin 'Phase4Tests.exe.config'), $testConfig, (New-Object Text.UTF8Encoding $false))

& $vbc /nologo /target:exe /optionstrict- /out:"$bin\Phase4Tests.exe" /r:"$bin\LenSyncAccounting.exe" /r:"$bin\MySql.Data.dll" `
    /r:System.Data.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll (Join-Path $here 'Phase4Tests.vb') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'test compile failed' }

Reset-TestDatabase
& (Join-Path $bin 'Phase4Tests.exe')
$failures = $LASTEXITCODE
if (-not $Keep) { Reset-TestDatabase }
if ($failures -ne 0) { throw "$failures test(s) failed" }
