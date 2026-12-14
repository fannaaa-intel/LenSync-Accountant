''' <summary>
''' Add / edit a revenue or expense category (Settings > Categories). A new category gets its own ledger account:
''' the report group (Cost of Services or Operating Expenses) is chosen when adding and can't change later, so past
''' reports keep their meaning. Saving goes through CategoryRepository (administrator, audited).
''' </summary>
Public Class frmCategoryEditor
    Inherits frmCardDialog

    Private ReadOnly _row As CategoryRow
    Private ReadOnly _isNew As Boolean
    Private ReadOnly txtName As RoundedTextBox = NewInput("e.g. Drone Photography", 100)
    Private ReadOnly txtDescription As RoundedTextBox = NewInput("What goes in this category (optional)", 255)
    Private ReadOnly cboApplies As New RoundedDropDown With {.Items = {"Operating expenses", "Inventory purchases", "Both"}}
    Private ReadOnly cboGroup As New RoundedDropDown With {.Items = {"Operating Expenses", "Cost of Services"}}
    Private ReadOnly chkCapitalise As CheckBox = NewCheckBox("Purchases in this category can be capitalised as equipment (fixed assets)")

    ''' <summary>The id of the category after saving.</summary>
    Public ReadOnly Property SavedId As Integer

    Public Sub New(row As CategoryRow)
        _row = row
        _isNew = row.Id = 0
        ContentWidth96 = 440
        Dim kind As String = If(row.Kind = CategoryKind.Revenue, "revenue", "expense")
        SetHeader("Settings · Categories", If(_isNew, $"Add {kind} category", $"Edit {kind} category"),
                  If(_isNew, If(row.Kind = CategoryKind.Revenue,
                                "A new ledger account (4xxx) is created for it; the Income Statement lists it under Revenue.",
                                "A new ledger account is created for it in the report group you choose (5xxx Cost of Services or 6xxx Operating Expenses)."),
                     $"Ledger account {row.AccountCode} {row.AccountName} · {row.AccountType}. The report group can't change."))
        AddField("Category Name", txtName)
        AddField("Description", txtDescription)
        If row.Kind = CategoryKind.Expense Then
            AddControlPair("Used For", cboApplies, If(_isNew, "Report Group", Nothing), If(_isNew, cboGroup, Nothing))
            AddRow(chkCapitalise, 8)
            cboApplies.SelectedIndex = Math.Max(0, Array.IndexOf(SettingsRules.AppliesTo, row.AppliesTo))
            cboGroup.SelectedIndex = If(row.AccountType = LedgerTypes.CostOfServices, 1, 0)
            chkCapitalise.Checked = row.CanCapitalise
        End If
        txtName.Text = row.Name
        txtDescription.Text = row.Description
        SetButtons(If(_isNew, "Add category", "Save changes"), "Cancel")
        TrackInputs(txtName, txtDescription, cboApplies, cboGroup, chkCapitalise)
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        txtName.Focus()
    End Sub

    Protected Overrides Async Sub OnPrimaryClick()
        Dim c As New CategoryRow With {
            .Kind = _row.Kind, .Id = _row.Id, .Name = txtName.Text.Trim(), .Description = txtDescription.Text.Trim(),
            .AppliesTo = If(_row.Kind = CategoryKind.Expense, SettingsRules.AppliesTo(Math.Max(0, cboApplies.SelectedIndex)), "Both"),
            .CanCapitalise = _row.Kind = CategoryKind.Expense AndAlso chkCapitalise.Checked,
            .AccountType = If(_row.Kind = CategoryKind.Revenue, LedgerTypes.Revenue,
                              If(_isNew, If(cboGroup.SelectedIndex = 1, LedgerTypes.CostOfServices, LedgerTypes.OperatingExpense), _row.AccountType))}
        Dim problem As String = SettingsRules.CategoryProblem(c)
        If problem IsNot Nothing Then
            ShowNotice(MessageKind.Error, problem)
            If problem.Contains("name") Then MarkErrors(txtName)
            Return
        End If
        SetBusy(True, "Saving…")
        Dim failure As String = Nothing
        Dim id As Integer = c.Id
        Try
            Await Task.Run(Sub()
                               If _isNew Then
                                   id = CategoryRepository.Add(c)
                               Else
                                   CategoryRepository.Update(c)
                               End If
                           End Sub)
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySql.Data.MySqlClient.MySqlException
            AppLog.Error("Saving the category failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            Return
        End If
        _SavedId = id
        DialogResult = DialogResult.OK
        Close()
    End Sub

End Class

