<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class frmMain
    Inherits frmBaseWindow

    'Form overrides dispose to clean up the component list.
    <System.Diagnostics.DebuggerNonUserCode()>
    Protected Overrides Sub Dispose(ByVal disposing As Boolean)
        Try
            If disposing AndAlso components IsNot Nothing Then
                components.Dispose()
            End If
        Finally
            MyBase.Dispose(disposing)
        End Try
    End Sub

    'Required by the Windows Form Designer
    Private components As System.ComponentModel.IContainer

    'NOTE: The following procedure is required by the Windows Form Designer
    'It can be modified using the Windows Form Designer.
    'Do not modify it using the code editor.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Me.pnlHeader = New System.Windows.Forms.Panel()
        Me.lblVersion = New System.Windows.Forms.Label()
        Me.lblBrandSubtitle = New System.Windows.Forms.Label()
        Me.lblBrand = New System.Windows.Forms.Label()
        Me.pnlAccent = New System.Windows.Forms.Panel()
        Me.pnlContent = New System.Windows.Forms.Panel()
        Me.cardSetup = New LenSyncAccounting.RoundedPanel()
        Me.btnSampleDialog = New LenSyncAccounting.RoundedButton()
        Me.btnTestConnection = New LenSyncAccounting.RoundedButton()
        Me.txtSample = New LenSyncAccounting.RoundedTextBox()
        Me.lblSampleCaption = New System.Windows.Forms.Label()
        Me.lblMessage = New System.Windows.Forms.Label()
        Me.lblConfigValue = New System.Windows.Forms.Label()
        Me.lblConfigCaption = New System.Windows.Forms.Label()
        Me.lblDbStatus = New System.Windows.Forms.Label()
        Me.lblDbCaption = New System.Windows.Forms.Label()
        Me.lblServerStatus = New System.Windows.Forms.Label()
        Me.lblServerCaption = New System.Windows.Forms.Label()
        Me.lblCardHint = New System.Windows.Forms.Label()
        Me.lblCardTitle = New System.Windows.Forms.Label()
        Me.pnlHeader.SuspendLayout()
        Me.pnlContent.SuspendLayout()
        Me.cardSetup.SuspendLayout()
        Me.SuspendLayout()
        '
        'pnlHeader
        '
        Me.pnlHeader.Controls.Add(Me.lblVersion)
        Me.pnlHeader.Controls.Add(Me.lblBrandSubtitle)
        Me.pnlHeader.Controls.Add(Me.lblBrand)
        Me.pnlHeader.Dock = System.Windows.Forms.DockStyle.Top
        Me.pnlHeader.Location = New System.Drawing.Point(0, 0)
        Me.pnlHeader.Name = "pnlHeader"
        Me.pnlHeader.Size = New System.Drawing.Size(1280, 64)
        Me.pnlHeader.TabIndex = 2
        '
        'lblVersion
        '
        Me.lblVersion.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.lblVersion.AutoSize = True
        Me.lblVersion.Location = New System.Drawing.Point(1200, 23)
        Me.lblVersion.Name = "lblVersion"
        Me.lblVersion.Size = New System.Drawing.Size(48, 19)
        Me.lblVersion.TabIndex = 2
        Me.lblVersion.Text = "v0.1.0"
        '
        'lblBrandSubtitle
        '
        Me.lblBrandSubtitle.AutoSize = True
        Me.lblBrandSubtitle.Location = New System.Drawing.Point(118, 23)
        Me.lblBrandSubtitle.Name = "lblBrandSubtitle"
        Me.lblBrandSubtitle.Size = New System.Drawing.Size(200, 19)
        Me.lblBrandSubtitle.TabIndex = 1
        Me.lblBrandSubtitle.Text = "Accounting Management System"
        '
        'lblBrand
        '
        Me.lblBrand.AutoSize = True
        Me.lblBrand.Location = New System.Drawing.Point(24, 17)
        Me.lblBrand.Name = "lblBrand"
        Me.lblBrand.Size = New System.Drawing.Size(86, 28)
        Me.lblBrand.TabIndex = 0
        Me.lblBrand.Text = "LenSync"
        '
        'pnlAccent
        '
        Me.pnlAccent.Dock = System.Windows.Forms.DockStyle.Top
        Me.pnlAccent.Location = New System.Drawing.Point(0, 64)
        Me.pnlAccent.Name = "pnlAccent"
        Me.pnlAccent.Size = New System.Drawing.Size(1280, 3)
        Me.pnlAccent.TabIndex = 1
        '
        'pnlContent
        '
        Me.pnlContent.Controls.Add(Me.cardSetup)
        Me.pnlContent.Dock = System.Windows.Forms.DockStyle.Fill
        Me.pnlContent.Location = New System.Drawing.Point(0, 67)
        Me.pnlContent.Name = "pnlContent"
        Me.pnlContent.Size = New System.Drawing.Size(1280, 693)
        Me.pnlContent.TabIndex = 0
        '
        'cardSetup
        '
        Me.cardSetup.Controls.Add(Me.btnSampleDialog)
        Me.cardSetup.Controls.Add(Me.btnTestConnection)
        Me.cardSetup.Controls.Add(Me.txtSample)
        Me.cardSetup.Controls.Add(Me.lblSampleCaption)
        Me.cardSetup.Controls.Add(Me.lblMessage)
        Me.cardSetup.Controls.Add(Me.lblConfigValue)
        Me.cardSetup.Controls.Add(Me.lblConfigCaption)
        Me.cardSetup.Controls.Add(Me.lblDbStatus)
        Me.cardSetup.Controls.Add(Me.lblDbCaption)
        Me.cardSetup.Controls.Add(Me.lblServerStatus)
        Me.cardSetup.Controls.Add(Me.lblServerCaption)
        Me.cardSetup.Controls.Add(Me.lblCardHint)
        Me.cardSetup.Controls.Add(Me.lblCardTitle)
        Me.cardSetup.Location = New System.Drawing.Point(340, 126)
        Me.cardSetup.Name = "cardSetup"
        Me.cardSetup.Padding = New System.Windows.Forms.Padding(28)
        Me.cardSetup.Size = New System.Drawing.Size(600, 440)
        Me.cardSetup.TabIndex = 0
        '
        'btnSampleDialog
        '
        Me.btnSampleDialog.ButtonStyle = LenSyncAccounting.RoundedButtonStyle.Secondary
        Me.btnSampleDialog.Location = New System.Drawing.Point(222, 370)
        Me.btnSampleDialog.Name = "btnSampleDialog"
        Me.btnSampleDialog.Size = New System.Drawing.Size(190, 42)
        Me.btnSampleDialog.TabIndex = 2
        Me.btnSampleDialog.Text = "Open sample dialog"
        '
        'btnTestConnection
        '
        Me.btnTestConnection.Location = New System.Drawing.Point(28, 370)
        Me.btnTestConnection.Name = "btnTestConnection"
        Me.btnTestConnection.Size = New System.Drawing.Size(182, 42)
        Me.btnTestConnection.TabIndex = 1
        Me.btnTestConnection.Text = "Test connection"
        '
        'txtSample
        '
        Me.txtSample.Location = New System.Drawing.Point(28, 306)
        Me.txtSample.Name = "txtSample"
        Me.txtSample.PlaceholderText = "Click here and type to try the rounded input box"
        Me.txtSample.Size = New System.Drawing.Size(544, 40)
        Me.txtSample.TabIndex = 0
        '
        'lblSampleCaption
        '
        Me.lblSampleCaption.AutoSize = True
        Me.lblSampleCaption.Location = New System.Drawing.Point(28, 282)
        Me.lblSampleCaption.Name = "lblSampleCaption"
        Me.lblSampleCaption.Size = New System.Drawing.Size(92, 19)
        Me.lblSampleCaption.TabIndex = 9
        Me.lblSampleCaption.Text = "Sample input"
        '
        'lblMessage
        '
        Me.lblMessage.Location = New System.Drawing.Point(28, 210)
        Me.lblMessage.Name = "lblMessage"
        Me.lblMessage.Size = New System.Drawing.Size(544, 60)
        Me.lblMessage.TabIndex = 10
        Me.lblMessage.Text = "Checking the connection…"
        '
        'lblConfigValue
        '
        Me.lblConfigValue.AutoEllipsis = True
        Me.lblConfigValue.Location = New System.Drawing.Point(180, 172)
        Me.lblConfigValue.Name = "lblConfigValue"
        Me.lblConfigValue.Size = New System.Drawing.Size(392, 22)
        Me.lblConfigValue.TabIndex = 11
        Me.lblConfigValue.Text = "—"
        '
        'lblConfigCaption
        '
        Me.lblConfigCaption.AutoSize = True
        Me.lblConfigCaption.Location = New System.Drawing.Point(28, 172)
        Me.lblConfigCaption.Name = "lblConfigCaption"
        Me.lblConfigCaption.Size = New System.Drawing.Size(78, 19)
        Me.lblConfigCaption.TabIndex = 12
        Me.lblConfigCaption.Text = "Connection"
        '
        'lblDbStatus
        '
        Me.lblDbStatus.AutoEllipsis = True
        Me.lblDbStatus.Location = New System.Drawing.Point(180, 140)
        Me.lblDbStatus.Name = "lblDbStatus"
        Me.lblDbStatus.Size = New System.Drawing.Size(392, 22)
        Me.lblDbStatus.TabIndex = 13
        Me.lblDbStatus.Text = "—"
        '
        'lblDbCaption
        '
        Me.lblDbCaption.AutoSize = True
        Me.lblDbCaption.Location = New System.Drawing.Point(28, 140)
        Me.lblDbCaption.Name = "lblDbCaption"
        Me.lblDbCaption.Size = New System.Drawing.Size(66, 19)
        Me.lblDbCaption.TabIndex = 14
        Me.lblDbCaption.Text = "Database"
        '
        'lblServerStatus
        '
        Me.lblServerStatus.AutoEllipsis = True
        Me.lblServerStatus.Location = New System.Drawing.Point(180, 108)
        Me.lblServerStatus.Name = "lblServerStatus"
        Me.lblServerStatus.Size = New System.Drawing.Size(392, 22)
        Me.lblServerStatus.TabIndex = 15
        Me.lblServerStatus.Text = "—"
        '
        'lblServerCaption
        '
        Me.lblServerCaption.AutoSize = True
        Me.lblServerCaption.Location = New System.Drawing.Point(28, 108)
        Me.lblServerCaption.Name = "lblServerCaption"
        Me.lblServerCaption.Size = New System.Drawing.Size(92, 19)
        Me.lblServerCaption.TabIndex = 16
        Me.lblServerCaption.Text = "MySQL server"
        '
        'lblCardHint
        '
        Me.lblCardHint.AutoSize = True
        Me.lblCardHint.Location = New System.Drawing.Point(28, 60)
        Me.lblCardHint.Name = "lblCardHint"
        Me.lblCardHint.Size = New System.Drawing.Size(380, 19)
        Me.lblCardHint.TabIndex = 17
        Me.lblCardHint.Text = "Phase 0: the app opens and talks to MySQL. Screens come next."
        '
        'lblCardTitle
        '
        Me.lblCardTitle.AutoSize = True
        Me.lblCardTitle.Location = New System.Drawing.Point(28, 24)
        Me.lblCardTitle.Name = "lblCardTitle"
        Me.lblCardTitle.Size = New System.Drawing.Size(116, 25)
        Me.lblCardTitle.TabIndex = 18
        Me.lblCardTitle.Text = "Setup check"
        '
        'frmMain
        '
        Me.AutoScaleDimensions = New System.Drawing.SizeF(96.0!, 96.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi
        Me.ClientSize = New System.Drawing.Size(1280, 760)
        Me.Controls.Add(Me.pnlContent)
        Me.Controls.Add(Me.pnlAccent)
        Me.Controls.Add(Me.pnlHeader)
        Me.Name = "frmMain"
        Me.pnlHeader.ResumeLayout(False)
        Me.pnlHeader.PerformLayout()
        Me.pnlContent.ResumeLayout(False)
        Me.cardSetup.ResumeLayout(False)
        Me.cardSetup.PerformLayout()
        Me.ResumeLayout(False)

    End Sub

    Friend WithEvents pnlHeader As Panel
    Friend WithEvents lblBrand As Label
    Friend WithEvents lblBrandSubtitle As Label
    Friend WithEvents lblVersion As Label
    Friend WithEvents pnlAccent As Panel
    Friend WithEvents pnlContent As Panel
    Friend WithEvents cardSetup As RoundedPanel
    Friend WithEvents lblCardTitle As Label
    Friend WithEvents lblCardHint As Label
    Friend WithEvents lblServerCaption As Label
    Friend WithEvents lblServerStatus As Label
    Friend WithEvents lblDbCaption As Label
    Friend WithEvents lblDbStatus As Label
    Friend WithEvents lblConfigCaption As Label
    Friend WithEvents lblConfigValue As Label
    Friend WithEvents lblMessage As Label
    Friend WithEvents lblSampleCaption As Label
    Friend WithEvents txtSample As RoundedTextBox
    Friend WithEvents btnTestConnection As RoundedButton
    Friend WithEvents btnSampleDialog As RoundedButton
End Class
