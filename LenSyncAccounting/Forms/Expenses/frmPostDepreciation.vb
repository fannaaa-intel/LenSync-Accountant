Imports MySql.Data.MySqlClient

''' <summary>
''' Post depreciation for a month (administrator, Phase 7.5). Shows the exact run the repository will create
''' (same plan): one Draft journal entry dated the month's last day, Dr Depreciation Expense per asset /
''' Cr Accumulated Depreciation. Months never run are caught up. It counts once posted in Journal Entries.
''' </summary>
Public Class frmPostDepreciation
    Inherits frmBaseDialog

    Private Const Width96 As Integer = 760
    Private Const Pad96 As Integer = 28
    Private Const FieldH96 As Integer = 40
    Private Const MonthsOffered As Integer = 24

    Private ReadOnly _today As Date
    Private ReadOnly _months As New List(Of Date)
    Private _plan As DepreciationPlan
    Private _planVersion As Integer
    Private _busy As Boolean
    Private _entryNo As String

    Private ReadOnly lblCaption As New Label()
    Private ReadOnly lblTitle As New Label()
    Private ReadOnly lblSub As New Label()
    Private ReadOnly lblMonth As New Label()
    Private ReadOnly cboMonth As New RoundedDropDown()
    Private ReadOnly dgvPlan As New ThemedGrid()
    Private ReadOnly ntcNotice As New NoticeBar()
    Private ReadOnly btnCancel As New RoundedButton()
    Private ReadOnly btnCreate As New RoundedButton()
    Private _totalsTop As Integer

    Public Event DataLoaded As EventHandler

    Public Sub New(Optional month As Date? = Nothing, Optional today As Date? = Nothing)
        _today = If(today, Date.Today).Date
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        KeyPreview = True
        Text = "Post depreciation"

        lblCaption.Font = UiTheme.FontCaption
        lblCaption.ForeColor = UiTheme.DarkGold
        lblCaption.AutoSize = True
        lblCaption.Text = "FIXED ASSETS  ·  DEPRECIATION (JOURNAL ENTRY)"
        lblTitle.Font = UiTheme.FontTitle
        lblTitle.ForeColor = UiTheme.TextPrimary
        lblTitle.AutoSize = True
        lblTitle.Text = "Post depreciation"
        lblSub.Font = UiTheme.FontBody
        lblSub.ForeColor = UiTheme.TextMuted
        lblSub.Text = "Straight-line, one run per month. This creates a Draft journal entry; it counts once an administrator posts it." &
                      Environment.NewLine & "Months that were never run are caught up in this entry."
        lblMonth.Text = "Month"
        lblMonth.Font = UiTheme.FontLabel
        lblMonth.ForeColor = UiTheme.TextPrimary
        lblMonth.AutoSize = True

        Dim last As Date = FixedAssetRules.MonthStart(_today).AddMonths(-1)
        For i As Integer = 0 To MonthsOffered - 1
            _months.Add(last.AddMonths(-i))
        Next
        cboMonth.Items = _months.Select(Function(m) FixedAssetRules.MonthName(m)).ToArray()
        cboMonth.AccessibleName = "Month"
        Dim wanted As Date = FixedAssetRules.MonthStart(If(month, last))
        cboMonth.SelectedIndex = Math.Max(0, _months.IndexOf(wanted))
        AddHandler cboMonth.SelectedIndexChanged, Sub(s, e) LoadPlan()

        dgvPlan.AccessibleName = "Depreciation lines"
        dgvPlan.EmptyText = "Loading…"
        dgvPlan.AddColumn("colAsset", "Asset", 18, 110)
        dgvPlan.AddColumn("colName", "Name", 46, 200)
        dgvPlan.AddColumn("colMonths", "Months", 12, 80, GetType(Integer), "0", rightAlign:=True)
        dgvPlan.AddColumn("colAmount", "Depreciation", 24, 120, GetType(Decimal), Formatters.PesoFormat, rightAlign:=True)

        ntcNotice.Visible = False
        btnCancel.Text = "Cancel"
        btnCancel.ButtonStyle = RoundedButtonStyle.Secondary
        btnCancel.DialogResult = DialogResult.Cancel
        CancelButton = btnCancel
        btnCreate.Text = "Create Draft Entry"
        btnCreate.ButtonStyle = RoundedButtonStyle.Primary
        btnCreate.Enabled = False
        AddHandler btnCreate.Click, Sub(s, e) Create()

        Controls.AddRange(New Control() {lblCaption, lblTitle, lblSub, lblMonth, cboMonth, dgvPlan, ntcNotice, btnCancel, btnCreate})
        Dim order As Control() = {cboMonth, dgvPlan, btnCancel, btnCreate}
        For i As Integer = 0 To order.Length - 1
            order(i).TabIndex = i
        Next
        ArrangeControls()
        TrackInputs(cboMonth)
        ResumeLayout(False)
    End Sub

    ''' <summary>Opens the dialog (administrators only). Returns the new Draft JE- number, or Nothing.</summary>
    Public Shared Function ShowFor(owner As IWin32Window, Optional month As Date? = Nothing) As String
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(owner, "Administrators only", "Only the administrator (owner) can post depreciation.")
            Return Nothing
        End If
        Using dlg As New frmPostDepreciation(month)
            Return If(dlg.ShowDialog(owner) = DialogResult.OK, dlg._entryNo, Nothing)
        End Using
    End Function

    Private Shared Function Dpi(v As Integer) As Integer
        Return UiHelper.Dpi(v)
    End Function

    Private Sub ArrangeControls()
        Dim pad As Integer = Dpi(Pad96)
        Dim w As Integer = Dpi(Width96)
        Dim inner As Integer = w - pad * 2
        Dim y As Integer = Dpi(24)
        lblCaption.Location = New Point(pad, y)
        y += lblCaption.PreferredHeight + Dpi(2)
        lblTitle.Location = New Point(pad - Dpi(3), y)
        y += lblTitle.PreferredHeight
        lblSub.Bounds = New Rectangle(pad, y, inner, UiTheme.FontBody.Height * 2 + Dpi(4))
        y = lblSub.Bottom + Dpi(14)
        lblMonth.Location = New Point(pad, y)
        cboMonth.Bounds = New Rectangle(pad, y + lblMonth.PreferredHeight + Dpi(5), Dpi(240), Dpi(FieldH96))
        y = cboMonth.Bottom + Dpi(16)
        dgvPlan.Bounds = New Rectangle(pad, y, inner, Dpi(200))
        _totalsTop = dgvPlan.Bottom + Dpi(6)
        y = _totalsTop + UiTheme.FontSmall.Height * 2 + Dpi(18)
        If ntcNotice.Visible Then
            ntcNotice.Bounds = New Rectangle(pad, y, inner, ntcNotice.PreferredHeightFor(inner))
            y = ntcNotice.Bottom + Dpi(14)
        End If
        Dim btnH As Integer = Dpi(40)
        Dim cw As Integer = TextRenderer.MeasureText(btnCreate.Text, btnCreate.Font).Width + Dpi(40)
        btnCreate.Bounds = New Rectangle(pad + inner - cw, y, cw, btnH)
        btnCancel.Bounds = New Rectangle(btnCreate.Left - Dpi(8) - Dpi(110), y, Dpi(110), btnH)
        ClientSize = New Size(w, y + btnH + Dpi(22))
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, 0, 0, ClientSize.Width, Dpi(4))
        End Using
        If _plan Is Nothing OrElse _plan.Problem.Length > 0 Then Return
        Dim pad As Integer = Dpi(Pad96)
        Dim inner As Integer = ClientSize.Width - pad * 2
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Dim l1 As String = $"Dr {FixedAssetRules.DepreciationAccountCode} Depreciation Expense {Formatters.Peso(_plan.Total)}  ·  " &
                           $"Cr {FixedAssetRules.AccumulatedAccountCode} Accumulated Depreciation {Formatters.Peso(_plan.Total)}  ·  Balanced"
        Dim l2 As String = $"Entry date {_plan.EntryDate.ToString("MMM d, yyyy", Formatters.Culture)} (last day of the month). " &
                           "Nothing changes until it is posted in Journal Entries."
        TextRenderer.DrawText(g, l1, UiTheme.FontSmall, New Rectangle(pad, _totalsTop, inner, UiTheme.FontSmall.Height), UiTheme.Success, one)
        TextRenderer.DrawText(g, l2, UiTheme.FontSmall, New Rectangle(pad, _totalsTop + UiTheme.FontSmall.Height + Dpi(2), inner, UiTheme.FontSmall.Height),
                              UiTheme.TextMuted, one)
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        LoadPlan()
    End Sub

    Private Async Sub LoadPlan()
        _planVersion += 1
        Dim version As Integer = _planVersion
        Dim month As Date = _months(Math.Max(0, cboMonth.SelectedIndex))
        Dim today As Date = _today
        btnCreate.Enabled = False
        Dim plan As DepreciationPlan = Nothing
        Dim failure As String = Nothing
        Try
            plan = Await Task.Run(Function() FixedAssetRepository.PlanDepreciation(month, today))
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Depreciation plan failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed OrElse version <> _planVersion Then Return
        _plan = plan
        dgvPlan.Rows.Clear()
        If failure IsNot Nothing Then
            dgvPlan.EmptyText = ""
            ShowNotice(MessageKind.Error, failure)
        ElseIf plan.Problem.Length > 0 Then
            dgvPlan.EmptyText = "No depreciation lines for this month."
            ShowNotice(MessageKind.Warning, plan.Problem)
        Else
            For Each l In plan.Lines
                dgvPlan.Rows.Add(l.AssetNo, l.AssetName, l.MonthsCovered, l.Amount)
            Next
            dgvPlan.ClearSelection()
            Dim caught As Integer = plan.Lines.Where(Function(l) l.MonthsCovered > 1).Count()
            If caught > 0 Then
                ShowNotice(MessageKind.Info, $"{Formatters.Count(caught, "asset", "assets")} had months that were never run; this entry catches them up.")
            Else
                HideNotice()
            End If
            btnCreate.Enabled = Not _busy
        End If
        Invalidate()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Async Sub Create()
        If _busy OrElse _plan Is Nothing OrElse _plan.Problem.Length > 0 Then Return
        Dim month As Date = _plan.Month
        Dim today As Date = _today
        _busy = True
        btnCreate.Enabled = False
        btnCancel.Enabled = False
        btnCreate.Text = "Creating…"
        UseWaitCursor = True
        Dim refused As String = Nothing
        Dim failure As String = Nothing
        Try
            _entryNo = Await Task.Run(Function() FixedAssetRepository.PostDepreciation(month, today))
        Catch ex As ActionRefusedException
            refused = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Posting depreciation failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        _busy = False
        UseWaitCursor = False
        btnCreate.Text = "Create Draft Entry"
        btnCancel.Enabled = True
        If refused IsNot Nothing Then
            ShowNotice(MessageKind.Warning, refused)
            LoadPlan()
        ElseIf failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            btnCreate.Enabled = True
        Else
            DialogResult = DialogResult.OK
            Close()
        End If
    End Sub

    Private Sub ShowNotice(kind As MessageKind, message As String)
        ntcNotice.ShowMessage(kind, message)
        ntcNotice.Visible = True
        ArrangeControls()
    End Sub

    Private Sub HideNotice()
        If Not ntcNotice.Visible Then Return
        ntcNotice.HideMessage()
        ntcNotice.Visible = False
        ArrangeControls()
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _busy Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

End Class
