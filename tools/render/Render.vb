Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.Linq
Imports System.Reflection
Imports System.Windows.Forms
Imports LenSyncAccounting

' Screenshot harness: renders the main window for a user at an exact client size, without logging in
' through the UI (no login_history / session rows are written). run.ps1 builds it and points its config
' at the TEST database. Read-only: it never presses Refresh, Verify or any other action.
'
' Usage: Render.exe <username> <width> <height> <out.png> <target>
'   dashboard[:Today|Week|Month|Year][:scroll]
'   income[:breakdowns][:scroll][:ctx=<NavContexts name>][:preset=<ucRevenue.DatePreset>]
'                                                                    e.g. income:ctx=ImportsToVerify, income:preset=Year
'   details:<Details|Invoice|History>[:<transaction no.>]            the income record dialog
'   screen:<AppScreen>                                               any other screen (placeholders)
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
        Dim start As MethodInfo = GetType(Session).GetMethod("Start", BindingFlags.Static Or BindingFlags.NonPublic)
        start.Invoke(Nothing, New Object() {user, 0})
        Dim w As Integer = Integer.Parse(args(1)), h As Integer = Integer.Parse(args(2))
        _out = args(3)
        _target = args(4).Split(":"c)

        _host = New Form With {.StartPosition = FormStartPosition.Manual, .Location = New Point(-5000, -5000),
                               .Size = New Size(300, 200), .ShowInTaskbar = False, .FormBorderStyle = FormBorderStyle.None}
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
                          If HasFlag("scroll") Then d.AutoScrollPosition = New Point(0, 10000)
                          Application.DoEvents()
                          Console.WriteLine($"dashboard client {d.ClientSize.Width}x{d.ClientSize.Height}, display {d.DisplayRectangle.Size}, vbar {d.VerticalScroll.Visible} hbar {d.HorizontalScroll.Visible}")
                          Dim dd = d.Data
                          If dd IsNot Nothing Then
                              Console.WriteLine($"  {dd.Range.Period} rev={dd.Current.Revenue} exp={dd.Current.Expenses} net={dd.Current.NetIncome} AR={dd.Attention.ReceivableBalance} unverified={dd.Attention.UnverifiedRevenue} dups={dd.Attention.DuplicateRevenue}")
                              Console.WriteLine("  top: " & String.Join(" | ", dd.TopServices.Select(Function(t) $"{t.Name} {t.Amount}")))
                          End If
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
                AddHandler rev.DataLoaded, AddressOf IncomeLoaded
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
        If data Is Nothing Then Fail("income load failed")
        Dim f As RevenueFilter = rev.CurrentFilter
        Dim s As RevenueSummary = data.Summary
        Console.WriteLine($"income {rev.SelectedPreset} {f.FromDate:yyyy-MM-dd}..{f.ToExclusive:yyyy-MM-dd} status={f.Status} review={f.Review} rows={data.Rows.Count} truncated={data.Truncated}")
        Console.WriteLine($"  total={s.TotalRevenue} payments={s.PaymentsReceived} ({s.PaymentsCount}) outstanding={s.Outstanding} ({s.OpenInvoices}) tx={s.Transactions} avg={s.AveragePerTransaction} unverified={s.UnverifiedInRange} dups={s.DuplicatesInRange}")
        Console.WriteLine("  periods: " & String.Join(" | ", data.PeriodTotals.Select(Function(p) $"{p.Label} {p.Amount}")))
        Console.WriteLine("  breakdowns: " & String.Join(" | ", data.Breakdowns.Select(Function(b) $"{b.Dimension} {b.Items.Count}")))
        If _target(0) = "income" Then
            Later(Sub()
                      If HasFlag("scroll") Then rev.AutoScrollPosition = New Point(0, 10000)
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

    Private Sub CaptureStage()
        Using bmp As New Bitmap(_stage.Width, _stage.Height)
            _stage.DrawToBitmap(bmp, New Rectangle(0, 0, bmp.Width, bmp.Height))
            bmp.Save(_out, ImageFormat.Png)
        End Using
        Console.WriteLine($"saved {_out} ({_stage.Width}x{_stage.Height})")
        Finish()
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
