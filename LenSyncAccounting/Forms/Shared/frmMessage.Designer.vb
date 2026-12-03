<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class frmMessage
    Inherits frmBaseDialog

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
        Me.pnlAccent = New System.Windows.Forms.Panel()
        Me.tlpBody = New System.Windows.Forms.TableLayoutPanel()
        Me.lblTitle = New System.Windows.Forms.Label()
        Me.lblMessage = New System.Windows.Forms.Label()
        Me.flpButtons = New System.Windows.Forms.FlowLayoutPanel()
        Me.btnOk = New LenSyncAccounting.RoundedButton()
        Me.btnCancel = New LenSyncAccounting.RoundedButton()
        Me.tlpBody.SuspendLayout()
        Me.flpButtons.SuspendLayout()
        Me.SuspendLayout()
        '
        'pnlAccent
        '
        Me.pnlAccent.Dock = System.Windows.Forms.DockStyle.Top
        Me.pnlAccent.Location = New System.Drawing.Point(0, 0)
        Me.pnlAccent.Name = "pnlAccent"
        Me.pnlAccent.Size = New System.Drawing.Size(456, 4)
        Me.pnlAccent.TabIndex = 0
        '
        'tlpBody
        '
        Me.tlpBody.AutoSize = True
        Me.tlpBody.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink
        Me.tlpBody.ColumnCount = 1
        Me.tlpBody.ColumnStyles.Add(New System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 400.0!))
        Me.tlpBody.Controls.Add(Me.lblTitle, 0, 0)
        Me.tlpBody.Controls.Add(Me.lblMessage, 0, 1)
        Me.tlpBody.Controls.Add(Me.flpButtons, 0, 2)
        Me.tlpBody.Location = New System.Drawing.Point(0, 4)
        Me.tlpBody.Margin = New System.Windows.Forms.Padding(0)
        Me.tlpBody.Name = "tlpBody"
        Me.tlpBody.Padding = New System.Windows.Forms.Padding(28, 22, 28, 24)
        Me.tlpBody.RowCount = 3
        Me.tlpBody.RowStyles.Add(New System.Windows.Forms.RowStyle())
        Me.tlpBody.RowStyles.Add(New System.Windows.Forms.RowStyle())
        Me.tlpBody.RowStyles.Add(New System.Windows.Forms.RowStyle())
        Me.tlpBody.Size = New System.Drawing.Size(456, 170)
        Me.tlpBody.TabIndex = 1
        '
        'lblTitle
        '
        Me.lblTitle.Anchor = CType((System.Windows.Forms.AnchorStyles.Left Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.lblTitle.AutoSize = True
        Me.lblTitle.Location = New System.Drawing.Point(28, 22)
        Me.lblTitle.Margin = New System.Windows.Forms.Padding(0, 0, 0, 8)
        Me.lblTitle.Name = "lblTitle"
        Me.lblTitle.Size = New System.Drawing.Size(400, 25)
        Me.lblTitle.TabIndex = 0
        Me.lblTitle.Text = "Title"
        '
        'lblMessage
        '
        Me.lblMessage.Anchor = CType((System.Windows.Forms.AnchorStyles.Left Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.lblMessage.AutoSize = True
        Me.lblMessage.Location = New System.Drawing.Point(28, 55)
        Me.lblMessage.Margin = New System.Windows.Forms.Padding(0, 0, 0, 22)
        Me.lblMessage.Name = "lblMessage"
        Me.lblMessage.Size = New System.Drawing.Size(400, 19)
        Me.lblMessage.TabIndex = 1
        Me.lblMessage.Text = "Message"
        '
        'flpButtons
        '
        Me.flpButtons.Anchor = CType((System.Windows.Forms.AnchorStyles.Left Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.flpButtons.AutoSize = True
        Me.flpButtons.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink
        Me.flpButtons.Controls.Add(Me.btnOk)
        Me.flpButtons.Controls.Add(Me.btnCancel)
        Me.flpButtons.FlowDirection = System.Windows.Forms.FlowDirection.RightToLeft
        Me.flpButtons.Location = New System.Drawing.Point(28, 96)
        Me.flpButtons.Margin = New System.Windows.Forms.Padding(0)
        Me.flpButtons.Name = "flpButtons"
        Me.flpButtons.Size = New System.Drawing.Size(400, 40)
        Me.flpButtons.TabIndex = 2
        Me.flpButtons.WrapContents = False
        '
        'btnOk
        '
        Me.btnOk.DialogResult = System.Windows.Forms.DialogResult.OK
        Me.btnOk.Location = New System.Drawing.Point(280, 0)
        Me.btnOk.Margin = New System.Windows.Forms.Padding(0)
        Me.btnOk.Name = "btnOk"
        Me.btnOk.Size = New System.Drawing.Size(120, 40)
        Me.btnOk.TabIndex = 0
        Me.btnOk.Text = "OK"
        '
        'btnCancel
        '
        Me.btnCancel.ButtonStyle = LenSyncAccounting.RoundedButtonStyle.Secondary
        Me.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel
        Me.btnCancel.Location = New System.Drawing.Point(150, 0)
        Me.btnCancel.Margin = New System.Windows.Forms.Padding(0, 0, 10, 0)
        Me.btnCancel.Name = "btnCancel"
        Me.btnCancel.Size = New System.Drawing.Size(120, 40)
        Me.btnCancel.TabIndex = 1
        Me.btnCancel.Text = "Cancel"
        '
        'frmMessage
        '
        Me.AcceptButton = Me.btnOk
        Me.AutoScaleDimensions = New System.Drawing.SizeF(96.0!, 96.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Dpi
        Me.AutoSize = True
        Me.AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink
        Me.CancelButton = Me.btnCancel
        Me.ClientSize = New System.Drawing.Size(456, 174)
        Me.Controls.Add(Me.tlpBody)
        Me.Controls.Add(Me.pnlAccent)
        Me.Name = "frmMessage"
        Me.tlpBody.ResumeLayout(False)
        Me.tlpBody.PerformLayout()
        Me.flpButtons.ResumeLayout(False)
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents pnlAccent As Panel
    Friend WithEvents tlpBody As TableLayoutPanel
    Friend WithEvents lblTitle As Label
    Friend WithEvents lblMessage As Label
    Friend WithEvents flpButtons As FlowLayoutPanel
    Friend WithEvents btnOk As RoundedButton
    Friend WithEvents btnCancel As RoundedButton
End Class
