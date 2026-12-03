''' <summary>
''' Main window. Phase 0: navy header + a "Setup check" card that tests the MySQL connection and
''' shows the reusable rounded controls. Phase 3 turns this into the shell with the icon sidebar
''' and a content panel that hosts the screens (UserControls).
''' </summary>
Public Class frmMain

    Public Sub New()
        InitializeComponent()
        ApplyTheme()
        UiHelper.SetDoubleBuffered(pnlContent)
        UiHelper.SetDoubleBuffered(pnlHeader)
    End Sub

    Private Sub ApplyTheme()
        Text = AppInfo.ProductTitle

        pnlHeader.BackColor = UiTheme.Navy
        pnlAccent.BackColor = UiTheme.Gold
        pnlContent.BackColor = UiTheme.PageBackground

        lblBrand.Font = UiTheme.FontBrand
        lblBrand.ForeColor = UiTheme.TextOnNavy
        lblBrand.Text = AppInfo.ProductName
        lblBrandSubtitle.Font = UiTheme.FontBody
        lblBrandSubtitle.ForeColor = UiTheme.Gold
        lblBrandSubtitle.Text = AppInfo.ProductSubtitle
        lblVersion.Font = UiTheme.FontSmall
        lblVersion.ForeColor = UiTheme.Gold
        lblVersion.Text = "v" & AppInfo.Version

        cardSetup.BackColor = UiTheme.White
        lblCardTitle.Font = UiTheme.FontHeading
        lblCardTitle.ForeColor = UiTheme.TextPrimary
        lblCardHint.ForeColor = UiTheme.TextMuted
        lblMessage.ForeColor = UiTheme.TextPrimary

        For Each caption As Label In {lblServerCaption, lblDbCaption, lblConfigCaption, lblSampleCaption}
            caption.Font = UiTheme.FontLabel
            caption.ForeColor = UiTheme.TextMuted
        Next
    End Sub

#Region "Layout"

    ' Layout (not Resize) runs after DPI scaling, so positions are right at any scale.
    Private Sub pnlHeader_Layout(sender As Object, e As LayoutEventArgs) Handles pnlHeader.Layout
        Dim h As Integer = pnlHeader.ClientSize.Height
        Dim sidePad As Integer = UiHelper.Dpi(24)
        lblBrand.Location = New Point(sidePad, (h - lblBrand.Height) \ 2)
        ' Subtitle sits on the brand's text baseline area.
        lblBrandSubtitle.Location = New Point(lblBrand.Right + UiHelper.Dpi(8),
                                              lblBrand.Top + (lblBrand.Height - lblBrandSubtitle.Height) \ 2 + UiHelper.Dpi(2))
        lblVersion.Location = New Point(pnlHeader.ClientSize.Width - lblVersion.Width - sidePad,
                                        (h - lblVersion.Height) \ 2)
    End Sub

    Private Sub pnlContent_Layout(sender As Object, e As LayoutEventArgs) Handles pnlContent.Layout
        UiHelper.CenterInParent(cardSetup)
    End Sub

#End Region

#Region "Connection test"

    Private Sub frmMain_Shown(sender As Object, e As EventArgs) Handles Me.Shown
        RunConnectionTest()
    End Sub

    Private Sub btnTestConnection_Click(sender As Object, e As EventArgs) Handles btnTestConnection.Click
        RunConnectionTest()
    End Sub

    Private Async Sub RunConnectionTest()
        btnTestConnection.Enabled = False
        btnTestConnection.Text = "Checking…"
        SetStatus(lblServerStatus, "Checking…", UiTheme.TextMuted)
        SetStatus(lblDbStatus, "Checking…", UiTheme.TextMuted)
        lblConfigValue.Text = "—"
        lblMessage.Text = "Contacting MySQL…"

        ' Runs off the UI thread so the window never freezes while MySQL is slow or down.
        Dim result As DbTestResult = Await Task.Run(Function() Db.TestConnection())
        If IsDisposed Then Return

        ShowResult(result)
        btnTestConnection.Text = "Test connection"
        btnTestConnection.Enabled = True
    End Sub

    Private Sub ShowResult(result As DbTestResult)
        lblConfigValue.Text = If(String.IsNullOrEmpty(result.ServerDisplay), "—", result.ServerDisplay)
        lblConfigValue.ForeColor = UiTheme.TextPrimary

        If result.ServerReachable Then
            SetStatus(lblServerStatus, "● Connected — " & result.ServerVersion, UiTheme.Success)
        Else
            SetStatus(lblServerStatus, "● Not reachable", UiTheme.Danger)
        End If

        If result.DatabaseExists Then
            SetStatus(lblDbStatus, "● " & result.DatabaseName & " found", UiTheme.Success)
        ElseIf result.ServerReachable Then
            SetStatus(lblDbStatus, "● " & result.DatabaseName & " not created yet", UiTheme.DarkGold)
        Else
            SetStatus(lblDbStatus, "● Not checked", UiTheme.TextMuted)
        End If

        lblMessage.Text = result.Message
        lblMessage.ForeColor = If(result.ServerReachable, UiTheme.TextPrimary, UiTheme.Danger)
    End Sub

    Private Shared Sub SetStatus(target As Label, text As String, color As Color)
        target.Text = text
        target.ForeColor = color
    End Sub

#End Region

    Private Sub btnSampleDialog_Click(sender As Object, e As EventArgs) Handles btnSampleDialog.Click
        Dim typed As String = txtSample.Text.Trim()
        Dim message As String =
            "Pop-up windows like this one keep a fixed size and open centered on the main window. " &
            "Press Enter or Esc to close." &
            If(typed.Length > 0, Environment.NewLine & Environment.NewLine & "You typed: " & typed, "")
        frmMessage.ShowInfo(Me, "Sample dialog", message)
    End Sub

End Class
