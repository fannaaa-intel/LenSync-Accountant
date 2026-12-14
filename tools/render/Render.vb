Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.Linq
Imports System.Reflection
Imports System.Windows.Forms
Imports LenSyncAccounting

' Screenshot harness: renders the main window for a user at an exact client size, without logging in
' through the UI (no login_history / session rows are written). run.ps1 builds it and points its config
' at the TEST database. Read-only: it never presses Refresh, Verify or any other action, except that the
' reports target presses Generate (which saves a report_history row in the test database).
'
' Usage: Render.exe <username> <width> <height> <out.png> <target>
'   dashboard[:Today|Week|Month|Year][:scroll]
'   income[:breakdowns][:all][:scroll][:ctx=<NavContexts name>][:preset=<ucRevenue.DatePreset>]
'                                                                    e.g. income:ctx=ImportsToVerify, income:preset=Year
'   details:<Details|Invoice|History>[:<transaction no.>]            the income record dialog
'   expenses[:all][:scroll][:preset=<ucRevenue.DatePreset>][:tab=<ExpenseSource>]   Payables (opens on Outstanding)
'   journal[:scroll]                                                 Journal Entries (admin)
'   addexpense[:<transaction no. to edit>]                           Add / Edit Operating Expense dialog
'   expdetails:<Details|Source|Adjustments|History>[:<no.>]          expense details dialog (default: an adjusted row)
'   adjust[:<transaction no.>]                                       Expense Adjustment dialog (default: first adjustable row)
'   reports[:comparison][:period=<ReportPeriodType>][:saved][:line=<line key, / for :>][:excluded][:history][:scroll]
'                                                                    Financial Reports: Generate (this month by default);
'                                                                    saved = reopen it from history; line / excluded /
'                                                                    history = capture that dialog instead
'   assets[:asset=<FA no.>][:menu]                                   Fixed Assets (admin)
'   payment[:<no.>]                                                  Record payment dialog (default: first verified bill with something to pay)
'   capitalise:<no.>[:threshold=<amount>]                            Capitalise dialog (threshold is set for the dialog, then restored)
'   depreciation[:ahead=<months>]                                    Post depreciation dialog, as if today were <months> later
'   asset:<FA no.>[:<tab 0-2>]                                       Fixed asset details dialog
'   dispose:<FA no.>                                                 Dispose dialog
'   users[:tab=<Users|Security|Activity>][:status=<filter index>][:user=<username>][:actions][:menu]
'                                                                    User Management (admin); actions = the row's Actions menu
'   account                                                          My Account (any role)
'   usereditor:<Add|Edit|View>[:<username>]                          Add / Edit / View user dialog
'   resetpw:<username>                                               Reset password dialog
'   screen:<AppScreen>                                               any other screen (placeholders)
'   login                                                            the login window (no one logged in; the user argument is ignored)
' Flag on any target: offline = the database is down (the connection string points at a closed port).
' Flags on income / expenses / journal: panel (Filters panel open), menu (Export menu open).
Module Render
    Private _main As frmMain
    Private _out As String
    Private _target As String()
    Private _host As Form
    Private _stage As Panel
    Private _periodSet As Boolean
    Private _presetSet As Boolean

    <STAThread>
    Sub Main(args As String())
        Application.EnableVisualStyles()
        If args.Length < 5 Then
            Console.Error.WriteLine("Usage: Render.exe <username> <width> <height> <out.png> <target>")
            Environment.Exit(2)
        End If
        Dim user As User = UserRepository.GetByUsername(args(0))
        If user Is Nothing Then
            Console.Error.WriteLine("No such user: " & args(0))
            Environment.Exit(2)
        End If
        Console.WriteLine($"database {Db.DatabaseName}, user {user.Username} ({user.Role})")
        Dim w As Integer = Integer.Parse(args(1)), h As Integer = Integer.Parse(args(2))
        _out = args(3)
        _target = args(4).Split(":"c)
        If HasFlag("offline") Then
            ' The database is "down": the same server address with a port nothing listens on.
            Dim dead As New MySql.Data.MySqlClient.MySqlConnectionStringBuilder(Db.ConnectionString) With {.Server = "127.0.0.1", .Port = 3399, .ConnectionTimeout = 3}
            Dim cs As System.Configuration.ConnectionStringSettings = System.Configuration.ConfigurationManager.ConnectionStrings(Db.ConnectionName)
            GetType(System.Configuration.ConfigurationElement).GetField("_bReadOnly", BindingFlags.Instance Or BindingFlags.NonPublic).SetValue(cs, False)
            cs.ConnectionString = dead.ConnectionString
            Console.WriteLine("offline: connection string points at 127.0.0.1:3399")
        End If
        _host = New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-5000, -5000),
                               .Size = New Size(300, 200), .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
        If _target(0) = "login" Then
            RenderLogin(w, h)
            Return
        End If
        Dim start As MethodInfo = GetType(Session).GetMethod("Start", BindingFlags.Static Or BindingFlags.NonPublic)
        start.Invoke(Nothing, New Object() {user, 0})

        _main = New frmMain()
        _main.TopLevel = False
        _main.FormBorderStyle = FormBorderStyle.None
        _main.WindowState = FormWindowState.Normal
        _main.MinimumSize = Size.Empty
        _main.Bounds = New Rectangle(0, 0, w, h)
        _host.Controls.Add(_main)
        AddHandler _main.Dashboard.DataLoaded, AddressOf DashboardLoaded
        AddHandler _host.Shown,
            Sub(s, e)
                _main.Show()
                ' Forms are clamped to the screen's max track size; a Panel is not. Move the shell's docked
                ' sidebar + content into a panel of the exact client size.
                _stage = New Panel With {.Bounds = New Rectangle(0, 0, w, h), .BackColor = Color.White}
                _host.Controls.Add(_stage)
                _stage.SuspendLayout()
                For Each c As Control In _main.Controls.Cast(Of Control)().ToList()
                    _stage.Controls.Add(c)
                Next
                _stage.ResumeLayout(True)
                _main.Visible = False
            End Sub
        ' Watchdog: never hang a batch run.
        Dim watchdog As New Timer With {.Interval = 60000}
        AddHandler watchdog.Tick, Sub() Fail("timed out")
        watchdog.Start()
        Application.Run(_host)
    End Sub

    ''' <summary>login[:offline]: the login window (nobody logged in) at the exact size, after its studio card has loaded.</summary>
    <System.Runtime.InteropServices.DllImport("user32.dll")>
    Private Function SetWindowPos(hWnd As IntPtr, after As IntPtr, x As Integer, y As Integer, cx As Integer, cy As Integer, flags As UInteger) As Boolean
    End Function

    Private Sub RenderLogin(w As Integer, h As Integer)
        Dim login As New frmLogin()
        AddHandler _host.Shown,
            Sub()
                _stage = New Panel With {.Bounds = New Rectangle(0, 0, w, h), .BackColor = Color.White}
                _host.Controls.Add(_stage)
                login.TopLevel = False
                login.FormBorderStyle = FormBorderStyle.None
                login.WindowState = FormWindowState.Normal
                login.MinimumSize = Size.Empty
                login.Bounds = New Rectangle(0, 0, w, h)
                _stage.Controls.Add(login)
                login.Show()
                ' Load sizes the window to this PC's screen (frmBaseWindow); put it back to the stage size.
                login.WindowState = FormWindowState.Normal
                login.Bounds = New Rectangle(0, 0, w, h)
                ' A Form's own size is capped near the screen size (1920 is wider than this PC's screen);
                ' a child window is not, so size it through Win32 as well.
                SetWindowPos(login.Handle, IntPtr.Zero, 0, 0, w, h, &H4 Or &H10)   ' SWP_NOZORDER | SWP_NOACTIVATE
                ' The brand card fades in and LoadStudio reads the settings (or finds the database down).
                Later(Sub()
                          Application.DoEvents()
                          Using bmp As New Bitmap(w, h)
                              _stage.DrawToBitmap(bmp, New Rectangle(0, 0, w, h))
                              bmp.Save(_out, ImageFormat.Png)
                          End Using
                          Dim brand As Control = DirectCast(GetType(frmLogin).GetField("pnlBrand", BindingFlags.Instance Or BindingFlags.NonPublic).GetValue(login), Control)
                          Console.WriteLine($"saved {_out} (login {w}x{h}; form client {login.ClientSize.Width}x{login.ClientSize.Height}, brand panel {brand.Bounds})")
                          _host.Close()
                      End Sub, 4000)
            End Sub
        Dim watchdog As New Timer With {.Interval = 60000}
        AddHandler watchdog.Tick, Sub() Fail("timed out")
        watchdog.Start()
        Application.Run(_host)
    End Sub

    ''' <summary>
    ''' The :scroll flag: screens scroll with a ContentScroller (slim themed bars) instead of AutoScroll, so
    ''' find its private _scroller field (on the type or a base type) and scroll to the end.
    ''' </summary>
    Private Sub ScrollToEnd(c As Control)
        Dim t As Type = c.GetType()
        While t IsNot Nothing
            For Each f In t.GetFields(BindingFlags.Instance Or BindingFlags.NonPublic Or BindingFlags.DeclaredOnly)
                If f.FieldType Is GetType(ContentScroller) Then
                    Dim sc As ContentScroller = TryCast(f.GetValue(c), ContentScroller)
                    If sc IsNot Nothing Then
                        sc.ScrollTo(0, 100000)
                        Return
                    End If
                End If
            Next
            t = t.BaseType
        End While
        Dim s As ScrollableControl = TryCast(c, ScrollableControl)
        If s IsNot Nothing Then s.AutoScrollPosition = New Point(0, 10000)
    End Sub

    Private Function Part(i As Integer) As String
        Return If(i < _target.Length, _target(i), "")
    End Function

    Private Function HasFlag(flag As String) As Boolean
        Return _target.Skip(1).Any(Function(t) String.Equals(t, flag, StringComparison.OrdinalIgnoreCase))
    End Function

    Private Sub DashboardLoaded(sender As Object, e As EventArgs)
        Dim d As ucDashboard = _main.Dashboard
        If _target(0) = "dashboard" AndAlso Not _periodSet Then
            _periodSet = True
            Dim p As DashboardPeriod
            If [Enum].TryParse(Part(1), p) AndAlso d.SelectedPeriod <> p Then
                d.SelectedPeriod = p   ' reloads; we come back here
                Return
            End If
        End If
        RemoveHandler _main.Dashboard.DataLoaded, AddressOf DashboardLoaded
        Select Case _target(0)
            Case "dashboard"
                Later(Sub()
                          If HasFlag("scroll") Then ScrollToEnd(d)
                          Application.DoEvents()
                          Console.WriteLine($"dashboard client {d.ClientSize.Width}x{d.ClientSize.Height}, display {d.DisplayRectangle.Size}, vbar {d.VerticalScroll.Visible} hbar {d.HorizontalScroll.Visible}")
                          Dim dd = d.Data
                          If dd IsNot Nothing Then
                              Console.WriteLine($"  {dd.Range.Period} rev={dd.Current.Revenue} exp={dd.Current.Expenses} net={dd.Current.NetIncome} AR={dd.Attention.ReceivableBalance} unverified={dd.Attention.UnverifiedRevenue} dups={dd.Attention.DuplicateRevenue}")
                              Console.WriteLine("  top: " & String.Join(" | ", dd.TopServices.Select(Function(t) $"{t.Name} {t.Amount}")))
                          End If
                          Dim sd = d.StaffData
                          If sd IsNot Nothing Then Console.WriteLine($"  staff today rev={sd.Revenue} (+{sd.PendingRevenue}) exp={sd.Expenses} (+{sd.PendingExpenses}) waiting={sd.Waiting.WaitingForApproval} mine={sd.MyPendingExpenses} recent={sd.MyRecent.Count} notices={sd.Notices.Count}")
                          CaptureStage()
                      End Sub)
            Case "income", "details"
                Dim ctx As String = Nothing
                Dim ctxPart As String = _target.FirstOrDefault(Function(t) t.StartsWith("ctx=", StringComparison.OrdinalIgnoreCase))
                If ctxPart IsNot Nothing Then
                    Dim f As FieldInfo = GetType(NavContexts).GetField(ctxPart.Substring(4))
                    If f Is Nothing Then Fail("unknown context " & ctxPart)
                    ctx = CStr(f.GetValue(Nothing))
                End If
                _main.Navigate(AppScreen.Income, ctx)
                Dim rev As ucRevenue = TryCast(_main.CurrentView, ucRevenue)
                If rev Is Nothing Then Fail("Income did not open")
                If HasFlag("breakdowns") Then rev.ShowBreakdowns = True
                If HasFlag("all") Then rev.View = ucRevenue.ListView.AllTransactions
                AddHandler rev.DataLoaded, AddressOf IncomeLoaded
            Case "expenses"
                Dim ectx As String = Nothing
                Dim ectxPart As String = _target.FirstOrDefault(Function(t) t.StartsWith("ctx=", StringComparison.OrdinalIgnoreCase))
                If ectxPart IsNot Nothing Then
                    Dim f As FieldInfo = GetType(NavContexts).GetField(ectxPart.Substring(4))
                    If f Is Nothing Then Fail("unknown context " & ectxPart)
                    ectx = CStr(f.GetValue(Nothing))
                End If
                _main.Navigate(AppScreen.Expenses, ectx)
                Dim ex As ucExpenses = TryCast(_main.CurrentView, ucExpenses)
                If ex Is Nothing Then Fail("Expenses did not open")
                Dim tabPart As String = _target.FirstOrDefault(Function(t) t.StartsWith("tab=", StringComparison.OrdinalIgnoreCase))
                If tabPart IsNot Nothing Then ex.SourceTab = DirectCast([Enum].Parse(GetType(ExpenseSource), tabPart.Substring(4)), ExpenseSource)
                If HasFlag("all") Then ex.View = ucExpenses.ListView.AllTransactions
                AddHandler ex.DataLoaded, AddressOf ExpensesLoaded
            Case "journal"
                _main.Navigate(AppScreen.JournalEntries, Nothing)
                Dim j As ucJournalEntries = TryCast(_main.CurrentView, ucJournalEntries)
                If j Is Nothing Then Fail("Journal Entries did not open")
                AddHandler j.DataLoaded,
                    Sub()
                        Console.WriteLine($"journal entries={If(j.Entries Is Nothing, 0, j.Entries.Count)}")
                        Later(Sub()
                                  If HasFlag("scroll") Then ScrollToEnd(j)
                                  Application.DoEvents()
                                  CaptureStage()
                              End Sub)
                    End Sub
            Case "reports"
                _main.Navigate(AppScreen.Reports)
                Dim rp As ucFinancialReports = TryCast(_main.CurrentView, ucFinancialReports)
                If rp Is Nothing Then Fail("Financial Reports did not open")
                AddHandler rp.DataLoaded, AddressOf ReportsLoaded
            Case "addexpense"
                Dim editNo As String = Part(1)
                Dim dlg As frmAddOperatingExpense = If(editNo.Length > 0, New frmAddOperatingExpense(FindExpense(editNo, Nothing).Id), New frmAddOperatingExpense())
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Case "expdetails"
                Dim tab As ExpenseDetailsTab = DirectCast([Enum].Parse(GetType(ExpenseDetailsTab), Part(1)), ExpenseDetailsTab)
                Dim row As ExpenseRow = FindExpense(Part(2), Function(r) r.PostedAdjustments > 0)
                Dim dlg As New frmExpenseDetails(row.Id, tab)
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Case "adjust"
                Dim row As ExpenseRow = FindExpense(Part(1), Function(r) r.CanAdjust AndAlso r.IsOperating)
                Dim dlg As New frmExpenseAdjustment(row.Id)
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Case "assets"
                _main.Navigate(AppScreen.FixedAssets, Nothing)
                Dim fa As ucFixedAssets = TryCast(_main.CurrentView, ucFixedAssets)
                If fa Is Nothing Then Fail("Fixed Assets did not open")
                AddHandler fa.DataLoaded,
                    Sub()
                        Console.WriteLine($"fixed assets={fa.Assets.Count}: " & String.Join(" | ", fa.Assets.Select(Function(a) $"{a.AssetNo} {a.BookValue}")))
                        Dim pick As String = Flag("asset")
                        If pick IsNot Nothing AndAlso Not fa.SelectAsset(pick) Then Fail("no asset " & pick)
                        Later(Sub()
                                  Application.DoEvents()
                                  CaptureStage()
                              End Sub, 1500)
                    End Sub
            Case "payment"
                Dim row As ExpenseRow = FindExpense(Part(1), Function(r) r.CanRecordPayment AndAlso r.IsVerified AndAlso r.AmountPaid > 0D)
                Dim dlg As New frmRecordPayment(row.Id)
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Case "capitalise"
                Dim row As ExpenseRow = FindExpense(Part(1), Nothing)
                Dim threshold As String = Flag("threshold")
                Dim before As Decimal = 0D
                If threshold IsNot Nothing Then
                    before = SetThreshold(Decimal.Parse(threshold, Globalization.CultureInfo.InvariantCulture))
                End If
                Dim dlg As New frmCapitaliseExpense(row.Id)
                If threshold IsNot Nothing Then AddHandler dlg.DataLoaded, Sub() SetThreshold(before)
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Case "depreciation"
                Dim ahead As Integer = If(Flag("ahead") Is Nothing, 0, Integer.Parse(Flag("ahead")))
                Dim dlg As New frmPostDepreciation(Nothing, Date.Today.AddMonths(ahead))
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Case "asset", "dispose"
                Dim a As FixedAssetRow = FixedAssetRepository.LoadPage(Date.Today).Assets.FirstOrDefault(Function(x) x.AssetNo = Part(1))
                If a Is Nothing Then Fail("no asset " & Part(1))
                If _target(0) = "asset" Then
                    Dim dlg As New frmFixedAssetDetails(a.Id, If(Part(2).Length > 0, Integer.Parse(Part(2)), 0))
                    ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
                Else
                    Dim dlg As New frmDisposeAsset(a)
                    ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.Shown, h)
                End If
            Case "users"
                _main.Navigate(AppScreen.Users, Nothing)
                Dim um As ucUserManagement = TryCast(_main.CurrentView, ucUserManagement)
                If um Is Nothing Then Fail("User Management did not open")
                AddHandler um.DataLoaded, AddressOf UsersLoaded
            Case "account"
                _main.Navigate(AppScreen.MyAccount, Nothing)
                ' The administrator's My Account opens inside Settings.
                Dim acc As ucMyAccount = TryCast(_main.CurrentView, ucMyAccount)
                If acc Is Nothing AndAlso TypeOf _main.CurrentView Is ucSettings Then acc = TryCast(DirectCast(_main.CurrentView, ucSettings).CurrentPanel, ucMyAccount)
                If acc Is Nothing Then Fail("My Account did not open")
                AddHandler acc.DataLoaded,
                    Sub()
                        Console.WriteLine($"my account: {acc.Account?.Username} {acc.Account?.Role} {acc.Account?.Status}")
                        Later(Sub()
                                  Application.DoEvents()
                                  CaptureStage()
                              End Sub)
                    End Sub
            Case "usereditor"
                Dim mode As UserEditorMode = DirectCast([Enum].Parse(GetType(UserEditorMode), Part(1)), UserEditorMode)
                Dim uid As Integer = 0
                If mode <> UserEditorMode.Add Then
                    Dim u As User = UserRepository.GetByUsername(Part(2))
                    If u Is Nothing Then Fail("no user " & Part(2))
                    uid = u.Id
                End If
                Dim dlg As New frmUserEditor(mode, uid)
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Case "resetpw"
                Dim u As User = UserRepository.GetByUsername(Part(1))
                If u Is Nothing Then Fail("no user " & Part(1))
                Dim dlg As New frmResetUserPassword(UserManagementRepository.GetUser(u.Id))
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.Shown, h)
            Case "settings"
                OpenSettings()
            Case "category"
                ' category:Revenue|Expense[:name] (no name = Add)
                Dim kind As CategoryKind = DirectCast([Enum].Parse(GetType(CategoryKind), Part(1)), CategoryKind)
                Dim row As CategoryRow = If(Part(2).Length = 0, New CategoryRow With {.Kind = kind},
                                            CategoryRepository.List(kind).FirstOrDefault(Function(c) c.Name = Part(2)))
                If row Is Nothing Then Fail("no category " & Part(2))
                Dim dlg As New frmCategoryEditor(row)
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.Shown, h)
            Case "addperiod"
                Dim dlg As New frmAddPeriod(PeriodRepository.NextMonthStart())
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.Shown, h)
            Case "restoredlg"
                Dim info As New Collections.Generic.Dictionary(Of String, String) From {
                    {"created_at", Date.Today.AddDays(-1).AddHours(18).ToString("yyyy-MM-dd HH:mm:ss", Globalization.CultureInfo.InvariantCulture)},
                    {"created_by", "admin"}, {"database", Db.DatabaseName}, {"app_version", AppInfo.Version}, {"attachments", "3"}, {"schema_version", "6"}}
                Dim dlg As New frmRestoreBackup($"LenSync_{Db.DatabaseName}_{Date.Today.AddDays(-1):yyyyMMdd}_180000{BackupService.FileExtension}", info)
                ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.Shown, h)
            Case "screen"
                Later(Sub()
                          StartMessageCloser()
                          _main.Navigate(DirectCast([Enum].Parse(GetType(AppScreen), Part(1)), AppScreen), "render test")
                          Application.DoEvents()
                          CaptureStage()
                      End Sub)
            Case Else
                Fail("unknown target " & _target(0))
        End Select
    End Sub

    Private _usersStage As Integer

    ''' <summary>settings[:section=Name][:scroll]: open Settings on a section, wait for its data, capture.</summary>
    Private Sub OpenSettings()
        Dim sv As ucSettings
        If Session.IsAdmin Then
            _main.Navigate(AppScreen.Settings, Flag("section"))
            sv = TryCast(_main.CurrentView, ucSettings)
        Else
            ' Staff never get past Navigate; show the screen's own refusal card (its second check) in the content panel.
            Dim content As Control = _stage.Controls.Cast(Of Control)().First(Function(c) c.Dock = DockStyle.Fill)
            sv = New ucSettings(Flag("section"), "Render") With {.Dock = DockStyle.Fill}
            For Each old As Control In content.Controls
                old.Visible = False   ' the dashboard is docked Fill too and would leave the new view no room
            Next
            content.Controls.Add(sv)
            sv.BringToFront()
        End If
        If sv Is Nothing Then Fail("Settings did not open")
        Console.WriteLine($"settings: allowed={sv.IsAllowed} section={sv.CurrentSection}")
        Dim capture As Action =
            Sub()
                Later(Sub()
                          Dim sc As ScrollableControl = TryCast(sv.CurrentPanel, ScrollableControl)
                          If HasFlag("scroll") AndAlso sc IsNot Nothing Then ScrollToEnd(sc)
                          Application.DoEvents()
                          CaptureStage()
                      End Sub, 900)
            End Sub
        Dim panel As Control = sv.CurrentPanel
        If TypeOf panel Is SettingsPanelBase Then
            Dim sp As SettingsPanelBase = DirectCast(panel, SettingsPanelBase)
            If sp.Loaded Then capture() Else AddHandler sp.DataLoaded, Sub() capture()
        ElseIf TypeOf panel Is ucUserManagement Then
            AddHandler DirectCast(panel, ucUserManagement).DataLoaded, Sub() capture()
        ElseIf TypeOf panel Is ucMyAccount Then
            AddHandler DirectCast(panel, ucMyAccount).DataLoaded, Sub() capture()
        Else
            capture()   ' refused (staff): the card is painted at once
        End If
    End Sub

    ''' <summary>users: list loaded → (tab switch → its data loaded) → filters → capture.</summary>
    Private Sub UsersLoaded(sender As Object, e As EventArgs)
        Dim um As ucUserManagement = DirectCast(sender, ucUserManagement)
        RemoveHandler um.DataLoaded, AddressOf UsersLoaded
        Console.WriteLine($"users={um.Data?.Users.Count} total={um.Data?.Total} active={um.Data?.CountStatus("Active")} pending={um.Data?.CountStatus("Pending")} locked={um.Data?.Locked} sessions={um.Data?.ActiveSessions.Count}")
        Dim status As String = Flag("status")
        If status IsNot Nothing Then um.ShowStatus(Integer.Parse(status))
        Dim pick As String = Flag("user")
        If pick IsNot Nothing AndAlso Not um.SelectUser(pick) Then Fail("no user row " & pick)
        Dim tabText As String = Flag("tab")
        Dim tab As ucUserManagement.Tab = If(tabText Is Nothing, ucUserManagement.Tab.Users,
                                            DirectCast([Enum].Parse(GetType(ucUserManagement.Tab), tabText), ucUserManagement.Tab))
        Dim capture As Action =
            Sub()
                Later(Sub()
                          Application.DoEvents()
                          If tab = ucUserManagement.Tab.Activity Then Console.WriteLine($"  activity rows={um.AuditRows.Count}")
                          If HasFlag("actions") Then
                              Using bmp As New Bitmap(_stage.Width, _stage.Height)
                                  _stage.DrawToBitmap(bmp, New Rectangle(0, 0, bmp.Width, bmp.Height))
                                  DrawMenu(bmp, um.ActionsMenu, um.ActionsButton)
                                  bmp.Save(_out, ImageFormat.Png)
                              End Using
                              Console.WriteLine($"saved {_out} ({_stage.Width}x{_stage.Height})")
                              Finish()
                          Else
                              CaptureStage()
                          End If
                      End Sub, 900)
            End Sub
        If tab <> ucUserManagement.Tab.Users Then
            AddHandler um.TabLoaded, Sub() If um.CurrentTab = tab Then capture()
            um.CurrentTab = tab
        Else
            capture()
        End If
    End Sub

    Private Sub IncomeLoaded(sender As Object, e As EventArgs)
        Dim rev As ucRevenue = DirectCast(sender, ucRevenue)
        Dim presetPart As String = _target.FirstOrDefault(Function(t) t.StartsWith("preset=", StringComparison.OrdinalIgnoreCase))
        If presetPart IsNot Nothing AndAlso Not _presetSet Then
            _presetSet = True
            Dim preset As ucRevenue.DatePreset = DirectCast([Enum].Parse(GetType(ucRevenue.DatePreset), presetPart.Substring(7)), ucRevenue.DatePreset)
            If rev.SelectedPreset <> preset Then
                rev.SetPreset(preset)   ' reloads; we come back here
                Return
            End If
        End If
        RemoveHandler rev.DataLoaded, AddressOf IncomeLoaded
        Dim data As RevenuePageData = rev.Data
        If data Is Nothing AndAlso HasFlag("offline") Then
            ' Expected: capture the screen with its "Cannot reach the MySQL server" notice.
            Later(Sub()
                      Application.DoEvents()
                      CaptureStage()
                  End Sub)
            Return
        End If
        If data Is Nothing Then Fail("income load failed")
        Dim f As RevenueFilter = rev.CurrentFilter
        Dim s As RevenueSummary = data.Summary
        Console.WriteLine($"income {rev.SelectedPreset} {f.FromDate:yyyy-MM-dd}..{f.ToExclusive:yyyy-MM-dd} status={f.Status} review={f.Review} rows={data.Rows.Count} truncated={data.Truncated}")
        Console.WriteLine($"  total={s.TotalRevenue} payments={s.PaymentsReceived} ({s.PaymentsCount}) outstanding={s.Outstanding} ({s.OpenInvoices}) tx={s.Transactions} avg={s.AveragePerTransaction} unverified={s.UnverifiedInRange} dups={s.DuplicatesInRange}")
        Console.WriteLine("  periods: " & String.Join(" | ", data.PeriodTotals.Select(Function(p) $"{p.Label} {p.Amount}")))
        Console.WriteLine("  breakdowns: " & String.Join(" | ", data.Breakdowns.Select(Function(b) $"{b.Dimension} {b.Items.Count}")))
        If _target(0) = "income" Then
            Later(Sub()
                      If HasFlag("scroll") Then ScrollToEnd(rev)
                      Application.DoEvents()
                      Console.WriteLine($"  view {rev.ClientSize.Width}x{rev.ClientSize.Height}, display {rev.DisplayRectangle.Size}, vbar {rev.VerticalScroll.Visible} hbar {rev.HorizontalScroll.Visible}")
                      CaptureStage()
                  End Sub)
            Return
        End If

        ' details:<tab>[:<transaction no.>] — open the dialog for that row (first row by default).
        Dim tab As RevenueDetailsTab = DirectCast([Enum].Parse(GetType(RevenueDetailsTab), Part(1)), RevenueDetailsTab)
        Dim txNo As String = Part(2)
        Dim row As RevenueRow = If(txNo.Length > 0,
                                   RevenueRepository.LoadRows(New RevenueFilter With {.Search = txNo, .FromDate = RevenueRepository.AllDatesFrom,
                                                                                     .ToExclusive = RevenueRepository.AllDatesTo, .Review = RevenueReview.All}).
                                       FirstOrDefault(Function(r) r.TransactionNo = txNo),
                                   data.Rows.FirstOrDefault())
        If row Is Nothing Then Fail("no row " & txNo)
        Dim dlg As New frmRevenueDetails(row.Id, tab) With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-6000, -6000),
                                                            .ShowInTaskbar = False}
        AddHandler dlg.DataLoaded,
            Sub()
                Later(Sub()
                          Application.DoEvents()
                          Dim d As RevenueDetail = dlg.Detail
                          If d IsNot Nothing Then Console.WriteLine($"  details {d.TransactionNo} {d.ReviewText} invoice {d.InvoiceNo} {d.InvoiceStatus} balance={d.InvoiceBalance} closed='{d.ClosedPeriodName}'")
                          Using bmp As New Bitmap(dlg.Width, dlg.Height)
                              dlg.DrawToBitmap(bmp, New Rectangle(0, 0, bmp.Width, bmp.Height))
                              bmp.Save(_out, ImageFormat.Png)
                          End Using
                          Console.WriteLine($"saved {_out} ({dlg.Width}x{dlg.Height})")
                          dlg.Close()
                          Finish()
                      End Sub)
            End Sub
        dlg.Show(_host)
    End Sub

    Private Sub ExpensesLoaded(sender As Object, e As EventArgs)
        Dim ex As ucExpenses = DirectCast(sender, ucExpenses)
        Dim presetPart As String = _target.FirstOrDefault(Function(t) t.StartsWith("preset=", StringComparison.OrdinalIgnoreCase))
        If presetPart IsNot Nothing AndAlso Not _presetSet Then
            _presetSet = True
            Dim preset As ucRevenue.DatePreset = DirectCast([Enum].Parse(GetType(ucRevenue.DatePreset), presetPart.Substring(7)), ucRevenue.DatePreset)
            If ex.SelectedPreset <> preset Then
                ex.SetPreset(preset)   ' reloads; we come back here
                Return
            End If
        End If
        RemoveHandler ex.DataLoaded, AddressOf ExpensesLoaded
        If ex.Data Is Nothing Then Fail("expenses load failed")
        Dim f As ExpenseFilter = ex.CurrentFilter
        Console.WriteLine($"expenses {ex.SelectedPreset} {f.FromDate:yyyy-MM-dd}..{f.ToExclusive:yyyy-MM-dd} source={f.Source} rows={ex.Data.Rows.Count}")
        Later(Sub()
                  If HasFlag("scroll") Then ScrollToEnd(ex)
                  Application.DoEvents()
                  CaptureStage()
              End Sub)
    End Sub

    Private _reportStage As Integer

    Private Function Flag(prefix As String) As String
        Dim p As String = _target.FirstOrDefault(Function(t) t.StartsWith(prefix & "=", StringComparison.OrdinalIgnoreCase))
        Return If(p Is Nothing, Nothing, p.Substring(prefix.Length + 1))
    End Function

    ''' <summary>reports: settings loaded → Generate → (saved: reopen from history) → capture the screen or a dialog.</summary>
    Private Sub ReportsLoaded(sender As Object, e As EventArgs)
        Dim rp As ucFinancialReports = DirectCast(sender, ucFinancialReports)
        _reportStage += 1
        Select Case _reportStage
            Case 1
                Dim period As String = Flag("period")
                If HasFlag("comparison") Then rp.ReportType = IncomeStatement.ComparisonTypeName
                If period IsNot Nothing Then rp.SetFilters(DirectCast([Enum].Parse(GetType(ReportPeriodType), period), ReportPeriodType), Date.Today)
                rp.GenerateNow()
                Return
            Case 2
                If rp.Statement Is Nothing Then Fail("Generate failed")
                If HasFlag("saved") Then
                    rp.OpenSaved(rp.Statement.HistoryId)
                    Return
                End If
        End Select
        RemoveHandler rp.DataLoaded, AddressOf ReportsLoaded
        Dim st As IncomeStatement = rp.Statement
        If st Is Nothing Then Fail("no statement")
        Console.WriteLine($"report {st.ReportNo} {st.PeriodLabel}: rev={st.TotalRevenue} cos={st.CostOfServices} gp={st.GrossProfit} opx={st.OperatingExpenses} net={st.NetIncome} " &
                          $"lines={st.Lines.Count} facts={st.Facts.Count} excluded={st.Excluded.Total} closed='{String.Join(", ", st.ClosedPeriods)}' fromHistory={st.FromHistory}")
        Dim lineKey As String = Flag("line")?.Replace("/"c, ":"c)   ' keys contain ":" (the target separator): written with "/"
        If lineKey IsNot Nothing Then
            Dim line As StatementLine = st.FindLine(lineKey)
            If line Is Nothing Then Fail("no line " & lineKey)
            Dim dlg As frmReportLineDetails = frmReportLineDetails.Create(st, line)
            ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Return
        End If
        If HasFlag("excluded") Then
            Dim dlg As frmReportLineDetails = frmReportLineDetails.Create(st, Nothing)
            ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Return
        End If
        If HasFlag("history") Then
            Dim dlg As New frmReportHistory()
            ShowDialogAndCapture(dlg, Sub(h) AddHandler dlg.DataLoaded, h)
            Return
        End If
        Later(Sub()
                  If HasFlag("scroll") Then ScrollToEnd(rp)
                  Application.DoEvents()
                  Console.WriteLine($"  view {rp.ClientSize.Width}x{rp.ClientSize.Height}, display {rp.DisplayRectangle.Size}, vbar {rp.VerticalScroll.Visible}")
                  CaptureStage()
              End Sub)
    End Sub

    ''' <summary>An expense row by number, or the first (newest) row that matches the predicate.</summary>
    ''' <summary>Sets studio_settings.capitalisation_threshold (test database only); returns the old value.</summary>
    Private Function SetThreshold(value As Decimal) As Decimal
        Using conn = Db.GetConnection()
            Dim old As Decimal
            Using cmd As New MySql.Data.MySqlClient.MySqlCommand("SELECT capitalisation_threshold FROM studio_settings WHERE id = 1", conn)
                old = Convert.ToDecimal(cmd.ExecuteScalar())
            End Using
            Using cmd As New MySql.Data.MySqlClient.MySqlCommand("UPDATE studio_settings SET capitalisation_threshold = @v WHERE id = 1", conn)
                cmd.Parameters.AddWithValue("@v", value)
                cmd.ExecuteNonQuery()
            End Using
            Console.WriteLine($"  capitalisation threshold {old} → {value}")
            Return old
        End Using
    End Function

    Private Function FindExpense(no As String, pick As Func(Of ExpenseRow, Boolean)) As ExpenseRow
        Dim rows As Collections.Generic.List(Of ExpenseRow) = ExpenseRepository.LoadRows(New ExpenseFilter With {
            .FromDate = RevenueRepository.AllDatesFrom, .ToExclusive = RevenueRepository.AllDatesTo, .Search = If(no, "")})
        Dim row As ExpenseRow = If(String.IsNullOrEmpty(no), rows.FirstOrDefault(pick), rows.FirstOrDefault(Function(r) r.TransactionNo = no))
        If row Is Nothing Then Fail("no expense row " & no)
        Console.WriteLine($"  expense {row.TransactionNo} {row.Source} {row.ReviewText} adj={row.PostedAdjustments}/{row.DraftAdjustments}")
        Return row
    End Function

    ''' <summary>Shows a dialog off-screen, waits for its DataLoaded, saves it as the PNG and closes.</summary>
    Private Sub ShowDialogAndCapture(dlg As Form, subscribe As Action(Of EventHandler))
        dlg.StartPosition = FormStartPosition.Manual
        dlg.Location = New Point(-6000, -6000)
        dlg.ShowInTaskbar = False
        subscribe(Sub()
                      Later(Sub()
                                Application.DoEvents()
                                Using bmp As New Bitmap(dlg.Width, dlg.Height)
                                    dlg.DrawToBitmap(bmp, New Rectangle(0, 0, bmp.Width, bmp.Height))
                                    bmp.Save(_out, ImageFormat.Png)
                                End Using
                                Console.WriteLine($"saved {_out} (dialog {dlg.Width}x{dlg.Height}, client {dlg.ClientSize.Width}x{dlg.ClientSize.Height})")
                                dlg.Close()
                                Finish()
                            End Sub)
                  End Sub)
        dlg.Show(_host)
    End Sub

    Private Sub Later(work As Action, Optional ms As Integer = 600)
        Dim t As New Timer With {.Interval = ms}
        AddHandler t.Tick,
            Sub()
                t.Stop()
                work()
            End Sub
        t.Start()
    End Sub

    ''' <summary>A refused screen shows a modal frmMessage; close it so the run never waits on it.</summary>
    Private Sub StartMessageCloser()
        Dim closer As New Timer With {.Interval = 300}
        AddHandler closer.Tick,
            Sub()
                For Each f As Form In Application.OpenForms.Cast(Of Form)().ToList()
                    If f.GetType().Name = "frmMessage" Then
                        Console.WriteLine("dismissed message: " & f.Text)
                        f.Close()
                    End If
                Next
            End Sub
        closer.Start()
    End Sub

    Private _picked As Boolean

    Private Function FindFacets(root As Control) As FilterFacetsButton
        For Each c As Control In root.Controls
            If TypeOf c Is FilterFacetsButton AndAlso c.Visible Then Return DirectCast(c, FilterFacetsButton)
            Dim inner As FilterFacetsButton = FindFacets(c)
            If inner IsNot Nothing Then Return inner
        Next
        Return Nothing
    End Function

    ''' <summary>
    ''' Flags for the Filters button: pick=&lt;facet title&gt;=&lt;item index&gt; (repeatable) sets filters first;
    ''' panel opens the Filters panel and draws it over the screenshot.
    ''' </summary>
    Private Sub CaptureStage()
        Dim facets As FilterFacetsButton = FindFacets(_stage)
        Dim picks As String() = _target.Where(Function(t) t.StartsWith("pick=", StringComparison.OrdinalIgnoreCase)).ToArray()
        If facets IsNot Nothing AndAlso picks.Length > 0 AndAlso Not _picked Then
            _picked = True
            For Each p In picks
                Dim kv As String() = p.Substring(5).Split("="c)
                Dim f = facets.Facets.FirstOrDefault(Function(x) x.Title = kv(0))
                If f Is Nothing Then Fail("no facet " & kv(0))
                f.Source.SelectedIndex = Integer.Parse(kv(1))
                Console.WriteLine($"  picked {f.Title} = {f.Source.SelectedItem}")
            Next
            Later(AddressOf CaptureStage, 2500)   ' let the reload finish
            Return
        End If
        Using bmp As New Bitmap(_stage.Width, _stage.Height)
            _stage.DrawToBitmap(bmp, New Rectangle(0, 0, bmp.Width, bmp.Height))
            If HasFlag("panel") AndAlso facets IsNot Nothing Then
                facets.OpenPanel()
                Application.DoEvents()
                Dim drop As ToolStripDropDown = DirectCast(GetType(FilterFacetsButton).GetField("_drop", BindingFlags.Instance Or BindingFlags.NonPublic).GetValue(facets), ToolStripDropDown)
                ' The real drop-down is clamped onto a screen (the host is off-screen); draw it where it opens: right-aligned under the button.
                Dim btn As Point = _stage.PointToClient(facets.PointToScreen(Point.Empty))
                Dim at As New Point(btn.X + facets.Width - drop.Width, btn.Y + facets.Height + 4)
                Using shot As New Bitmap(drop.Width, drop.Height)
                    drop.DrawToBitmap(shot, New Rectangle(0, 0, drop.Width, drop.Height))
                    Using g As Graphics = Graphics.FromImage(bmp)
                        g.DrawImage(shot, at)
                    End Using
                End Using
                Console.WriteLine($"  panel {drop.Width}x{drop.Height} at {at}")
                drop.Close()
            End If
            If HasFlag("menu") Then DrawExportMenu(bmp)
            bmp.Save(_out, ImageFormat.Png)
        End Using
        Console.WriteLine($"saved {_out} ({_stage.Width}x{_stage.Height})")
        Finish()
    End Sub

    ''' <summary>Flag menu: opens the current screen's Export menu and draws it where it opens (below-left of its button).</summary>
    Private Sub DrawExportMenu(bmp As Bitmap)
        Dim view As Object = _main.CurrentView
        Dim menuProp As PropertyInfo = view.GetType().GetProperty("ExportMenu")
        Dim btnProp As PropertyInfo = view.GetType().GetProperty("ExportButton")
        If menuProp Is Nothing OrElse btnProp Is Nothing Then Fail("screen has no Export menu")
        DrawMenu(bmp, DirectCast(menuProp.GetValue(view), ContextMenuStrip), DirectCast(btnProp.GetValue(view), Control))
    End Sub

    ''' <summary>Opens a drop-down menu under its button and draws it into the screenshot.</summary>
    Private Sub DrawMenu(bmp As Bitmap, menu As ContextMenuStrip, btn As Control)
        If Not btn.Visible Then Fail("menu button is hidden")
        ThemedMenu.ShowBelow(menu, btn)
        Application.DoEvents()
        Dim pos As Point = _stage.PointToClient(btn.PointToScreen(Point.Empty))
        Dim at As New Point(pos.X + btn.Width - menu.Width, pos.Y + btn.Height + UiHelper.Dpi(4))
        Using shot As New Bitmap(menu.Width, menu.Height)
            menu.DrawToBitmap(shot, New Rectangle(0, 0, menu.Width, menu.Height))
            Using g As Graphics = Graphics.FromImage(bmp)
                g.DrawImage(shot, at)
            End Using
        End Using
        Console.WriteLine($"  export menu {menu.Width}x{menu.Height} at {at}: " &
                          String.Join(" | ", menu.Items.Cast(Of ToolStripItem)().Where(Function(i) i.Available).Select(Function(i) i.Text)))
        menu.Close()
    End Sub

    Private Sub Fail(message As String)
        Console.Error.WriteLine("FAILED: " & message)
        Finish()
        Environment.Exit(1)
    End Sub

    ''' <summary>Leaves without writing a logout row for this fake session.</summary>
    Private Sub Finish()
        Dim clear As MethodInfo = GetType(Session).GetMethod("Clear", BindingFlags.Static Or BindingFlags.NonPublic)
        clear.Invoke(Nothing, Nothing)
        If _main IsNot Nothing Then _main.LoggedOut = True
        _host?.Close()
    End Sub
End Module
