# Builds LenSync, compiles the screenshot harness (Render.vb) and renders the screens into tools\render\out\.
# The harness's config is pointed at the TEST database (default lensync_accounting_test), never the dev one.
# Usage:  powershell -ExecutionPolicy Bypass -File tools\render\run.ps1 [-Only name1,name2] [-Database name] [-NoBuild]
param(
    [string[]]$Only,
    [string]$Database = 'lensync_accounting_test',
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })   # -File passes "a,b" as one string
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$bin = Join-Path $here 'bin'
$out = Join-Path $here 'out'
$msbuild = if ($env:MSBUILD) { $env:MSBUILD } else { 'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe' }
$vbc = Join-Path (Split-Path $msbuild) 'Roslyn\vbc.exe'

if ($Database -eq 'lensync_accounting_db') { throw 'Render against the test database, not the dev one.' }

if (-not $NoBuild) {
    & $msbuild (Join-Path $repo 'LenSyncAccounting.sln') /t:Build /p:Configuration=Debug /nologo /v:minimal | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'build failed' }
}
if (Test-Path $bin) { Remove-Item $bin -Recurse -Force -Confirm:$false }
New-Item -ItemType Directory -Force $bin | Out-Null
New-Item -ItemType Directory -Force $out | Out-Null
# Everything the app needs, but not the SMTP secret file (the harness never sends email).
Get-ChildItem (Join-Path $repo 'LenSyncAccounting\bin\Debug') -File |
    Where-Object { $_.Name -ne 'smtp.secret.config' } |
    Copy-Item -Destination $bin

$config = Get-Content (Join-Path $bin 'LenSyncAccounting.exe.config') -Raw
$testConfig = $config -replace 'Database=[^;"]+', "Database=$Database"
if ($testConfig -notmatch "Database=$Database;") { throw 'could not point the harness config at the test database' }
[IO.File]::WriteAllText((Join-Path $bin 'Render.exe.config'), $testConfig, (New-Object Text.UTF8Encoding $false))

& $vbc /nologo /target:exe /optionstrict- /out:"$bin\Render.exe" /r:"$bin\LenSyncAccounting.exe" `
    /r:"$bin\MySql.Data.dll" /r:System.Data.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Configuration.dll (Join-Path $here 'Render.vb') | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'harness compile failed' }

# name, user, width, height, target
$jobs = @(
    @('admin_1366_dashboard',        'admin',  1366, 697,  'dashboard:Month'),
    @('admin_1920_dashboard',        'admin',  1920, 1001, 'dashboard:Month'),
    @('staff_1366_dashboard',        'staff1', 1366, 697,  'dashboard:Today'),
    @('staff_1920_dashboard',        'staff1', 1920, 1001, 'dashboard:Today'),
    @('admin_1366_income',           'admin',  1366, 697,  'income'),
    @('admin_1920_income',           'admin',  1920, 1001, 'income'),
    @('staff_1366_income',           'staff1', 1366, 697,  'income'),
    @('admin_1920_expenses',         'admin',  1920, 1001, 'expenses'),
    @('staff_1366_expenses',         'staff1', 1366, 697,  'expenses'),
    @('admin_1366_income_all',       'admin',  1366, 697,  'income:all'),
    @('admin_1366_expenses_all',     'admin',  1366, 697,  'expenses:all'),
    @('admin_1366_income_year',      'admin',  1366, 697,  'income:preset=Year'),
    @('admin_1366_income_scrolled',  'admin',  1366, 697,  'income:preset=Year:scroll'),
    @('admin_1920_income_year',      'admin',  1920, 1001, 'income:preset=Year'),
    @('staff_1366_income_year',      'staff1', 1366, 697,  'income:preset=Year'),
    @('staff_1920_income_year',      'staff1', 1920, 1001, 'income:preset=Year'),
    @('admin_1366_breakdowns',       'admin',  1366, 697,  'income:breakdowns:preset=Year'),
    @('admin_1920_breakdowns',       'admin',  1920, 1001, 'income:breakdowns:preset=Year'),
    @('admin_1366_income_verify',    'admin',  1366, 697,  'income:ctx=ImportsToVerify'),
    @('staff_1366_income_dups',      'staff1', 1366, 697,  'income:ctx=LikelyDuplicates'),
    @('admin_1366_income_balances',  'admin',  1366, 697,  'income:ctx=BalancesDue'),
    @('admin_details_details',       'admin',  1366, 697,  'details:Details:REV-000117'),
    @('admin_details_invoice',       'admin',  1366, 697,  'details:Invoice:REV-000117'),
    @('admin_details_history',       'admin',  1366, 697,  'details:History:REV-000117'),
    @('staff_1366_reports_refused',  'staff1', 1366, 697,  'screen:Reports'),
    @('admin_1366_expenses',         'admin',  1366, 697,  'expenses'),
    @('admin_1920_expenses_year',    'admin',  1920, 1001, 'expenses:preset=Year'),
    @('staff_1366_expenses_year',    'staff1', 1366, 697,  'expenses:preset=Year'),
    @('admin_1366_expenses_custom',  'admin',  1366, 697,  'expenses:preset=Custom:tab=Operating'),
    @('admin_1366_expenses_inventory','admin', 1366, 697,  'expenses:preset=Year:tab=Inventory'),
    @('admin_1920_expenses_operating','admin', 1920, 1001, 'expenses:preset=Year:tab=Operating'),
    @('staff_1920_expenses_year',    'staff1', 1920, 1001, 'expenses:preset=Year'),
    @('admin_1366_journal',          'admin',  1366, 697,  'journal'),
    @('admin_1920_journal',          'admin',  1920, 1001, 'journal'),
    @('staff_1366_journal_refused',  'staff1', 1366, 697,  'screen:JournalEntries'),
    @('admin_dlg_addexpense',        'admin',  1366, 697,  'addexpense'),
    @('staff_dlg_addexpense',        'staff1', 1366, 697,  'addexpense'),
    @('admin_dlg_expdetails',        'admin',  1366, 697,  'expdetails:Details'),
    @('admin_dlg_expdetails_source', 'admin',  1366, 697,  'expdetails:Source'),
    @('admin_dlg_expdetails_adj',    'admin',  1366, 697,  'expdetails:Adjustments'),
    @('staff_dlg_expdetails',        'staff1', 1366, 697,  'expdetails:Details'),
    @('admin_dlg_adjust',            'admin',  1366, 697,  'adjust'),
    @('admin_1366_expenses_filtered','admin',  1366, 697,  'expenses:preset=Year:pick=Category=2:pick=Review=1'),
    @('admin_1366_expenses_panel',   'admin',  1366, 697,  'expenses:preset=Year:pick=Review=1:panel'),
    @('admin_1920_income_filtered',  'admin',  1920, 1001, 'income:preset=Year:pick=Service=1:pick=Review=2'),
    @('staff_1366_income_panel',     'staff1', 1366, 697,  'income:preset=Year:panel'),
    @('admin_1366_income_export',    'admin',  1366, 697,  'income:preset=Year:menu'),
    @('staff_1920_income_export',    'staff1', 1920, 1001, 'income:preset=Year:menu'),
    @('admin_1366_breakdowns_export','admin',  1366, 697,  'income:breakdowns:preset=Year:menu'),
    @('admin_1366_expenses_export',  'admin',  1366, 697,  'expenses:preset=Year:tab=Operating:menu'),
    @('staff_1366_expenses_export',  'staff1', 1366, 697,  'expenses:preset=Year:menu'),
    @('admin_1920_expenses_export',  'admin',  1920, 1001, 'expenses:preset=Year:tab=Inventory:menu'),
    @('admin_1366_journal_export',   'admin',  1366, 697,  'journal:menu'),
    @('admin_1920_journal_export',   'admin',  1920, 1001, 'journal:menu'),
    @('admin_1366_reports',          'admin',  1366, 697,  'reports'),
    @('admin_1920_reports',          'admin',  1920, 1001, 'reports'),
    @('admin_1366_reports_quarter',  'admin',  1366, 697,  'reports:period=Quarterly'),
    @('admin_1920_reports_quarter',  'admin',  1920, 1001, 'reports:period=Quarterly'),
    @('admin_1366_reports_saved',    'admin',  1366, 697,  'reports:saved'),
    @('admin_1366_comparison',       'admin',  1366, 697,  'reports:comparison'),
    @('admin_1366_comparison_end',   'admin',  1366, 697,  'reports:comparison:scroll'),
    @('admin_1920_comparison_quarter', 'admin', 1920, 1001, 'reports:comparison:period=Quarterly'),
    @('admin_dlg_report_line',       'admin',  1366, 697,  'reports:period=Quarterly:line=TOTAL/OPX'),
    @('admin_dlg_report_net',        'admin',  1366, 697,  'reports:line=NET'),
    @('admin_dlg_report_excluded',   'admin',  1366, 697,  'reports:period=Quarterly:excluded'),
    @('admin_dlg_report_history',    'admin',  1366, 697,  'reports:history'),
    # Phase 7.5: payments against bills, fixed assets and depreciation
    @('admin_1366_dashboard_scroll', 'admin',  1366, 697,  'dashboard:Month:scroll'),
    @('staff_1366_dashboard_scroll', 'staff1', 1366, 697,  'dashboard:Today:scroll'),
    @('admin_1366_assets',           'admin',  1366, 697,  'assets:asset=FA-000001'),
    @('admin_1920_assets',           'admin',  1920, 1001, 'assets:asset=FA-000001'),
    @('admin_1366_assets_export',    'admin',  1366, 697,  'assets:menu'),
    @('staff_1366_assets_refused',   'staff1', 1366, 697,  'screen:FixedAssets'),
    @('staff_1920_assets_refused',   'staff1', 1920, 1001, 'screen:FixedAssets'),
    @('admin_1366_expenses_rejected', 'admin',  1366, 697,  'expenses:ctx=MyRejectedExpenses'),
    @('staff_1366_expenses_rejected', 'staff1', 1366, 697,  'expenses:ctx=MyRejectedExpenses'),
    @('admin_1366_expenses_payverify','admin', 1366, 697,  'expenses:ctx=PaymentsToVerify'),
    @('admin_dlg_payment',           'admin',  1366, 697,  'payment:EXP-000034'),
    @('admin_1920_dlg_payment',      'admin',  1920, 1001, 'payment:EXP-000034'),
    @('staff_dlg_payment',           'staff1', 1366, 697,  'payment:EXP-000034'),
    @('staff_1920_dlg_payment',      'staff1', 1920, 1001, 'payment:EXP-000034'),
    @('admin_dlg_expdetails_payments','admin', 1366, 697,  'expdetails:Payments:EXP-000021'),
    @('admin_1920_dlg_expdetails_payments','admin', 1920, 1001, 'expdetails:Payments:EXP-000021'),
    @('staff_dlg_expdetails_payments','staff1',1366, 697,  'expdetails:Payments:EXP-000036'),
    @('staff_1920_dlg_expdetails_payments','staff1',1920, 1001, 'expdetails:Payments:EXP-000036'),
    @('admin_dlg_capitalise',        'admin',  1366, 697,  'capitalise:EXP-000021:threshold=5000'),
    @('admin_1920_dlg_capitalise',   'admin',  1920, 1001, 'capitalise:EXP-000021:threshold=5000'),
    @('admin_dlg_capitalise_refused','admin',  1366, 697,  'capitalise:EXP-000021'),
    @('admin_dlg_depreciation',      'admin',  1366, 697,  'depreciation:ahead=1'),
    @('admin_1920_dlg_depreciation', 'admin',  1920, 1001, 'depreciation:ahead=1'),
    @('admin_dlg_depreciation_done', 'admin',  1366, 697,  'depreciation'),
    @('admin_dlg_asset',             'admin',  1366, 697,  'asset:FA-000001:0'),
    @('admin_dlg_asset_schedule',    'admin',  1920, 1001, 'asset:FA-000001:1'),
    @('admin_dlg_dispose',           'admin',  1366, 697,  'dispose:FA-000001'),
    # Phase 8: User Management (admin) and My Account (both roles)
    @('admin_1366_users',            'admin',  1366, 697,  'users'),
    @('admin_1920_users',            'admin',  1920, 1001, 'users'),
    @('admin_1366_users_pending',    'admin',  1366, 697,  'users:user=staff3'),
    @('admin_1366_users_actions',    'admin',  1366, 697,  'users:user=staff2:actions'),
    @('admin_1366_users_export',     'admin',  1366, 697,  'users:menu'),
    @('admin_1366_users_security',   'admin',  1366, 697,  'users:tab=Security'),
    @('admin_1920_users_security',   'admin',  1920, 1001, 'users:tab=Security'),
    @('admin_1366_users_activity',   'admin',  1366, 697,  'users:tab=Activity'),
    @('admin_1920_users_activity',   'admin',  1920, 1001, 'users:tab=Activity'),
    @('staff_1366_users_refused',    'staff1', 1366, 697,  'screen:Users'),
    @('staff_1920_users_refused',    'staff1', 1920, 1001, 'screen:Users'),
    @('staff_1366_account',          'staff1', 1366, 697,  'account'),
    @('staff_1920_account',          'staff1', 1920, 1001, 'account'),
    @('admin_1366_account',          'admin',  1366, 697,  'account'),
    @('admin_1920_account',          'admin',  1920, 1001, 'account'),
    @('admin_dlg_user_add',          'admin',  1366, 697,  'usereditor:Add'),
    @('admin_dlg_user_edit',         'admin',  1366, 697,  'usereditor:Edit:staff1'),
    @('admin_dlg_user_view',         'admin',  1366, 697,  'usereditor:View:staff2'),
    @('admin_1920_dlg_user_view',    'admin',  1920, 1001, 'usereditor:View:staff2'),
    @('admin_dlg_resetpw',           'admin',  1366, 697,  'resetpw:staff2'),
    # Phase 9: Settings (every section at both sizes, its dialogs; staff refused)
    @('admin_1366_settings_general'             , 'admin' , 1366, 697, 'settings:section=General'),
    @('admin_1920_settings_general'             , 'admin' , 1920, 1001, 'settings:section=General'),
    @('admin_1366_settings_categories'          , 'admin' , 1366, 697, 'settings:section=Categories'),
    @('admin_1920_settings_categories'          , 'admin' , 1920, 1001, 'settings:section=Categories'),
    @('admin_1366_settings_periods'             , 'admin' , 1366, 697, 'settings:section=AccountingPeriods'),
    @('admin_1920_settings_periods'             , 'admin' , 1920, 1001, 'settings:section=AccountingPeriods'),
    @('admin_1366_settings_useraccess'          , 'admin' , 1366, 697, 'settings:section=UserAccess'),
    @('admin_1920_settings_useraccess'          , 'admin' , 1920, 1001, 'settings:section=UserAccess'),
    @('admin_1366_settings_notifications'       , 'admin' , 1366, 697, 'settings:section=Notifications'),
    @('admin_1920_settings_notifications'       , 'admin' , 1920, 1001, 'settings:section=Notifications'),
    @('admin_1366_settings_email'               , 'admin' , 1366, 697, 'settings:section=Email'),
    @('admin_1920_settings_email'               , 'admin' , 1920, 1001, 'settings:section=Email'),
    @('admin_1366_settings_backup'              , 'admin' , 1366, 697, 'settings:section=Backup'),
    @('admin_1920_settings_backup'              , 'admin' , 1920, 1001, 'settings:section=Backup'),
    @('admin_1366_settings_audittrail'          , 'admin' , 1366, 697, 'settings:section=AuditTrail'),
    @('admin_1920_settings_audittrail'          , 'admin' , 1920, 1001, 'settings:section=AuditTrail'),
    @('admin_1366_settings_systeminfo'          , 'admin' , 1366, 697, 'settings:section=SystemInfo'),
    @('admin_1920_settings_systeminfo'          , 'admin' , 1920, 1001, 'settings:section=SystemInfo'),
    @('admin_1366_settings_myaccount'           , 'admin' , 1366, 697, 'settings:section=MyAccount'),
    @('admin_1920_settings_myaccount'           , 'admin' , 1920, 1001, 'settings:section=MyAccount'),
    @('admin_1366_settings_general_scroll'      , 'admin' , 1366, 697, 'settings:section=General:scroll'),
    @('admin_1366_settings_categories_scroll'   , 'admin' , 1366, 697, 'settings:section=Categories:scroll'),
    @('admin_1366_settings_backup_scroll'       , 'admin' , 1366, 697, 'settings:section=Backup:scroll'),
    @('admin_dlg_category_add'                  , 'admin' , 1366, 697, 'category:Expense'),
    @('admin_dlg_category_edit'                 , 'admin' , 1366, 697, 'category:Revenue:Photo Packages'),
    @('admin_dlg_add_period'                    , 'admin' , 1366, 697, 'addperiod'),
    @('admin_dlg_restore'                       , 'admin' , 1366, 697, 'restoredlg'),
    @('staff_1366_settings_refused'             , 'staff1', 1366, 697, 'screen:Settings'),
    @('staff_1366_settings_direct'              , 'staff1', 1366, 697, 'settings'),
    # Phase 10: login, staff refusals at 1920, the database down, and a freshly installed studio with its own name / logo
    @('login_1366'                              , 'admin' , 1366, 697, 'login'),
    @('login_1920'                              , 'admin' , 1920, 1001, 'login'),
    @('staff_1920_reports_refused'              , 'staff1', 1920, 1001, 'screen:Reports'),
    @('staff_1920_journal_refused'              , 'staff1', 1920, 1001, 'screen:JournalEntries'),
    @('staff_1920_settings_refused'             , 'staff1', 1920, 1001, 'screen:Settings'),
    @('offline_1366_login'                      , 'admin' , 1366, 697, 'login:offline'),
    @('offline_1366_dashboard'                  , 'admin' , 1366, 697, 'dashboard:Month:offline'),
    @('offline_1366_income'                     , 'staff1', 1366, 697, 'income:offline'),
    @('offline_1366_account'                    , 'staff1', 1366, 697, 'account:offline'),
    @('fresh_1366_login'                        , 'admin' , 1366, 697, 'login', 'fresh'),
    @('fresh_1366_dashboard'                    , 'admin' , 1366, 697, 'dashboard:Month', 'fresh'),
    @('fresh_1366_reports'                      , 'admin' , 1366, 697, 'reports', 'fresh'),
    @('fresh_1366_settings_general'             , 'admin' , 1366, 697, 'settings:section=General', 'fresh'),
    @('fresh_1366_staff_income'                 , 'staff1', 1366, 697, 'income:preset=Year', 'fresh')
)

# The 'fresh' jobs show a new studio: its name, address and logo (fresh_logo.png) are written to the test database
# first and the old values put back afterwards.
$mysql = if ($env:MYSQL) { $env:MYSQL } else { 'C:\xampp\mysql\bin\mysql.exe' }
$freshSaved = $null
function Set-FreshStudio {
    $script:freshSaved = (& $mysql -uroot -N -B $Database -e "SELECT HEX(studio_name), HEX(address), COALESCE(HEX(logo), ''), HEX(COALESCE(logo_file_name, '')) FROM studio_settings WHERE id = 1") -split "`t"
    $hex = [BitConverter]::ToString([IO.File]::ReadAllBytes((Join-Path $here 'fresh_logo.png'))).Replace('-', '')
    & $mysql -uroot $Database -e ("UPDATE studio_settings SET studio_name = 'Aparri Lens & Light Studio', address = 'Rizal St., Centro, Aparri, Cagayan', " +
                                  "logo = 0x$hex, logo_file_name = 'fresh_logo.png' WHERE id = 1")
    if ($LASTEXITCODE -ne 0) { throw 'could not set the fresh-install studio' }
}
function Restore-Studio {
    if (-not $script:freshSaved) { return }
    $s = $script:freshSaved
    $logo = if ($s[2]) { "X'$($s[2])'" } else { 'NULL' }
    $file = if ($s[3]) { "X'$($s[3])'" } else { 'NULL' }
    & $mysql -uroot $Database -e "UPDATE studio_settings SET studio_name = X'$($s[0])', address = X'$($s[1])', logo = $logo, logo_file_name = $file WHERE id = 1"
    $script:freshSaved = $null
}

$failed = 0
foreach ($j in $jobs) {
    if ($Only -and ($Only -notcontains $j[0])) { continue }
    if ($j.Count -gt 5 -and $j[5] -eq 'fresh' -and -not $freshSaved) { Set-FreshStudio }
    if (-not ($j.Count -gt 5 -and $j[5] -eq 'fresh') -and $freshSaved) { Restore-Studio }
    $png = Join-Path $out "$($j[0]).png"
    $stdout = Join-Path $out "$($j[0]).out.txt"
    $stderr = Join-Path $out "$($j[0]).err.txt"
    $p = Start-Process -FilePath (Join-Path $bin 'Render.exe') -ArgumentList (@($j[1], $j[2], $j[3], $png, $j[4]) | ForEach-Object { if ("$_" -match '\s') { '"' + $_ + '"' } else { $_ } }) `
         -NoNewWindow -Wait -PassThru -WorkingDirectory $bin -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    "== $($j[0]) -> exit $($p.ExitCode)"
    Get-Content $stdout
    Get-Content $stderr | Select-Object -First 12
    if ($p.ExitCode -ne 0) { $failed++ }
}
Restore-Studio
if ($failed -gt 0) { throw "$failed render(s) failed" }
