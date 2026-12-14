Imports MySql.Data.MySqlClient

''' <summary>What frmUserEditor is opened for.</summary>
Public Enum UserEditorMode
    Add
    Edit
    View
End Enum

''' <summary>
''' Add / Edit / View user (User Management, administrator only). Fields as in the mockup: Full name, Username,
''' Email, Contact number, User role, Account status and, when adding, a Temporary password (generated, can be
''' replaced) that the user must change at the first log-in. View shows the same fields read-only plus the
''' account's security details, with an Edit button. Saving goes through UserManagementRepository (which checks
''' the role again, the last-administrator rule and writes the audit row).
''' </summary>
Public Class frmUserEditor
    Inherits frmCardDialog

    Private _mode As UserEditorMode
    Private ReadOnly _id As Integer
    Private _user As UserRow
    Private _changed As Boolean
    Private ReadOnly _policy As PasswordPolicy

    Private ReadOnly txtFullName As RoundedTextBox = NewInput("Enter full name", UserRules.MaxFullName)
    Private ReadOnly txtUsername As RoundedTextBox = NewInput("Enter username", 50)
    Private ReadOnly txtEmail As RoundedTextBox = NewInput("Enter email", UserRules.MaxEmail)
    Private ReadOnly txtContact As RoundedTextBox = NewInput("Enter contact number", UserRules.MaxContact)
    Private ReadOnly cboRole As New RoundedDropDown()
    Private ReadOnly cboStatus As New RoundedDropDown()
    Private ReadOnly txtPassword As RoundedTextBox = NewInput("Enter temporary password", PasswordPolicy.MaxLength, password:=True)
    Private ReadOnly lnkGenerate As New LinkLabel()
    Private ReadOnly mtrStrength As New PasswordStrengthMeter()
    Private ReadOnly fldInfo As New DetailFieldColumns()
    Private _lblPassword As Label
    Private _generateRow As Panel

    ''' <summary>Raised after the dialog has loaded its data (render tool).</summary>
    Public Event DataLoaded As EventHandler

    Public Sub New(mode As UserEditorMode, Optional id As Integer = 0)
        _mode = mode
        _id = id
        _policy = AuthService.GetSettingsOrDefaults().GetPasswordPolicy()
        ContentWidth96 = 560
        Text = AppInfo.ProductName & " — User"

        cboRole.Items = UserRules.Roles
        cboRole.AccessibleName = "User role"
        cboStatus.AccessibleName = "Account status"
        txtPassword.ShowPasswordToggle = True
        mtrStrength.Policy = _policy
        lnkGenerate.Text = "Generate another password"
        lnkGenerate.AutoSize = True
        lnkGenerate.Font = UiTheme.FontSmall
        lnkGenerate.LinkColor = UiTheme.SecondaryBlue
        lnkGenerate.ActiveLinkColor = UiTheme.Navy
        lnkGenerate.BackColor = UiTheme.White
        AddHandler lnkGenerate.LinkClicked, Sub(s, e) GeneratePassword()
        AddHandler txtPassword.TextChanged, Sub(s, e) mtrStrength.Evaluate(txtPassword.Text, txtUsername.Text)
        AddHandler txtUsername.TextChanged, Sub(s, e) If _mode = UserEditorMode.Add Then mtrStrength.Evaluate(txtPassword.Text, txtUsername.Text)
        fldInfo.BackColor = UiTheme.White

        SetHeader("User Management", "", "")
        AddFieldPair("Full Name", txtFullName, "Username", txtUsername)
        AddFieldPair("Email Address", txtEmail, "Contact Number", txtContact)
        AddControlPair("User Role", cboRole, "Account Status", cboStatus)
        AddRow(fldInfo, 6, Function(w) InfoHeight())
        _lblPassword = AddField("Temporary Password", txtPassword, 6)
        AddRow(mtrStrength, 6, Function(w) mtrStrength.PreferredHeightFor(w))
        _generateRow = AddPair(lnkGenerate, Nothing, 8)
        ApplyMode()
        TrackInputs(txtFullName, txtUsername, txtEmail, txtContact, cboRole, cboStatus, txtPassword)
    End Sub

    ''' <summary>Opens the editor (administrators only). Returns True when something was saved (reload the list).</summary>
    Public Shared Function ShowFor(owner As IWin32Window, mode As UserEditorMode, Optional id As Integer = 0) As Boolean
        If Not Session.IsAdmin Then
            frmMessage.ShowWarning(owner, "Administrators only", "User Management is for the studio's administrator (owner) only.")
            Return False
        End If
        Using dlg As New frmUserEditor(mode, id)
            dlg.ShowDialog(owner)
            Return dlg._changed
        End Using
    End Function

    Public ReadOnly Property Mode As UserEditorMode
        Get
            Return _mode
        End Get
    End Property

    Private Function InfoHeight() As Integer
        Return If(_mode = UserEditorMode.View, (UiTheme.FontBody.Height + UiHelper.Dpi(7)) * 6 + UiTheme.FontCaption.Height + UiHelper.Dpi(14), 0)
    End Function

    Private Sub ApplyMode()
        Dim isAdd As Boolean = _mode = UserEditorMode.Add
        Dim isView As Boolean = _mode = UserEditorMode.View
        Select Case _mode
            Case UserEditorMode.Add
                SetHeader("User Management", "Add user",
                          "Create an account for an employee. Give them the temporary password: they choose their own at the first log-in.")
                SetButtons("Save User", "Cancel")
            Case UserEditorMode.Edit
                SetHeader("User Management", "Edit user", If(_user Is Nothing, "Loading…", $"{_user.UserCode}  ·  {_user.Username}"))
                SetButtons("Save User", "Cancel")
            Case Else
                SetHeader("User Management", If(_user Is Nothing, "User", _user.FullName),
                          If(_user Is Nothing, "Loading…", $"{_user.UserCode}  ·  {_user.Username}  ·  {_user.Role}  ·  {_user.StatusText}"))
                SetButtons("Edit", "Close")
        End Select
        ' Pending only for an account that is still waiting; a new account can't start suspended.
        If isAdd Then
            cboStatus.Items = {UserStatuses.Active, UserStatuses.Pending, UserStatuses.Inactive}
        ElseIf _user IsNot Nothing AndAlso _user.Status = UserStatuses.Pending Then
            cboStatus.Items = UserRules.Statuses
        Else
            cboStatus.Items = {UserStatuses.Active, UserStatuses.Inactive, UserStatuses.Suspended}
        End If
        For Each t In {txtFullName, txtUsername, txtEmail, txtContact}
            t.ReadOnly = isView
        Next
        cboRole.Enabled = Not isView
        cboStatus.Enabled = Not isView
        btnPrimary.Enabled = Not isView OrElse (_user IsNot Nothing AndAlso Not _user.IsDeleted)
        SetRowVisible(fldInfo, isView)
        SetRowVisible(txtPassword, isAdd)
        SetRowVisible(mtrStrength, isAdd)
        SetRowVisible(_generateRow, isAdd)
        SetRowVisible(_lblPassword, isAdd)
        btnPrimary.ButtonStyle = RoundedButtonStyle.Primary
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        If _mode = UserEditorMode.Add Then
            cboRole.SelectedIndex = Array.IndexOf(UserRules.Roles, UserRoles.Staff)
            cboStatus.SelectedIndex = 0
            GeneratePassword()
            MarkClean()
            txtFullName.Focus()
            RaiseEvent DataLoaded(Me, EventArgs.Empty)
        Else
            LoadUser()
        End If
    End Sub

    Private Async Sub LoadUser()
        SetBusy(True, "Loading…")
        Dim id As Integer = _id
        Dim failure As String = Nothing
        Try
            _user = Await Task.Run(Function() UserManagementRepository.GetUser(id))
            If _user Is Nothing Then failure = "This account no longer exists."
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("User load failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            btnPrimary.Enabled = False
        Else
            If _mode = UserEditorMode.Edit AndAlso _user.IsDeleted Then _mode = UserEditorMode.View
            FillFields()
            ApplyMode()
            If _user.IsDeleted Then
                ShowNotice(MessageKind.Info, $"Deleted {Formatters.ShortDate(_user.DeletedAt.Value)} by {_user.DeletedByName}. Deleted accounts are kept for the records and can't be changed.")
            ElseIf _mode = UserEditorMode.Edit AndAlso _user.Id = Session.CurrentUser.Id Then
                ShowNotice(MessageKind.Info, "This is your own account: its role and status can only be changed by another administrator.")
                cboRole.Enabled = False
                cboStatus.Enabled = False
            End If
            MarkClean()
            If _mode = UserEditorMode.Edit Then txtFullName.Focus() Else btnSecondary.Focus()
        End If
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Private Sub FillFields()
        Dim u As UserRow = _user
        txtFullName.Text = u.FullName
        txtUsername.Text = u.Username
        txtEmail.Text = u.Email
        txtContact.Text = u.ContactNo
        cboRole.SelectedIndex = Array.IndexOf(UserRules.Roles, u.Role)
        ApplyMode()
        cboStatus.SelectedIndex = Array.IndexOf(cboStatus.Items, u.Status)
        Dim d = Function(x As DateTime?) If(x.HasValue, x.Value.ToString("MMM d, yyyy h:mm tt", Formatters.Culture), "—")
        Dim left As New List(Of DetailField) From {
            DetailField.Heading("Account"),
            New DetailField("User ID", u.UserCode),
            New DetailField("Date created", d(u.CreatedAt)),
            New DetailField("Created by", If(u.CreatedByName.Length > 0, u.CreatedByName, "Self sign-up")),
            New DetailField("Approved", If(u.ApprovedAt.HasValue, u.ApprovedAt.Value.ToString("MMM d, yyyy", Formatters.Culture) & " · " & u.ApprovedByName, "—")),
            New DetailField("Sessions open", u.ActiveSessions.ToString(Formatters.Culture))}
        Dim right As New List(Of DetailField) From {
            DetailField.Heading("Log-in and security"),
            New DetailField("Last login", d(u.LastLoginAt)),
            New DetailField("Failed tries", u.FailedLoginAttempts.ToString(Formatters.Culture),
                            If(u.FailedLoginAttempts > 0, UiTheme.Danger, UiTheme.TextPrimary)),
            New DetailField("Locked", If(u.IsLocked, "Yes, since " & d(u.LockedAt), "No"), If(u.IsLocked, UiTheme.Danger, UiTheme.TextPrimary)),
            New DetailField("Password set", d(u.PasswordChangedAt)),
            New DetailField("Must change", If(u.MustChangePassword, "Yes (temporary password)", "No"))}
        fldInfo.SetColumns(New List(Of List(Of DetailField)) From {left, right})
    End Sub

    Private Sub GeneratePassword()
        txtPassword.Text = UserRules.NewTemporaryPassword(_policy, txtUsername.Text)
        mtrStrength.Evaluate(txtPassword.Text, txtUsername.Text)
    End Sub

    Private Function ReadInput() As UserInput
        Return New UserInput With {
            .FullName = txtFullName.Text, .Username = txtUsername.Text, .Email = txtEmail.Text, .ContactNo = txtContact.Text,
            .Role = cboRole.SelectedItem, .Status = cboStatus.SelectedItem}
    End Function

    Protected Overrides Async Sub OnPrimaryClick()
        If _mode = UserEditorMode.View Then
            ' View → Edit in place.
            If _user Is Nothing OrElse _user.IsDeleted Then Return
            _mode = UserEditorMode.Edit
            HideNotice()
            FillFields()
            ApplyMode()
            MarkClean()
            If _user.Id = Session.CurrentUser.Id Then
                cboRole.Enabled = False
                cboStatus.Enabled = False
            End If
            txtFullName.Focus()
            Return
        End If

        HideNotice()
        Dim input As UserInput = ReadInput()
        ' Quick checks here so the right box is marked; the repository checks everything again.
        Dim box As RoundedTextBox = Nothing
        Dim problem As String = Nothing
        If input.FullName.Trim().Length < 2 Then
            box = txtFullName : problem = "Enter the full name."
        ElseIf Not Validators.IsValidUsername(input.Username.Trim()) Then
            box = txtUsername : problem = "Usernames are 3-50 characters: letters, numbers, dot, underscore or hyphen."
        ElseIf Not Validators.IsValidEmail(input.Email) Then
            box = txtEmail : problem = "Enter a valid email address."
        ElseIf Not UserRules.IsValidContact(input.ContactNo) Then
            box = txtContact : problem = "Enter a contact number of at least 7 digits (digits, spaces, + - ( ))."
        ElseIf input.Role.Length = 0 OrElse input.Status.Length = 0 Then
            problem = "Choose a role and an account status."
        ElseIf _mode = UserEditorMode.Add Then
            problem = _policy.Problem(txtPassword.Text, input.Username.Trim())
            If problem IsNot Nothing Then
                box = txtPassword
                problem = "Temporary password: " & problem
            End If
        End If
        If problem IsNot Nothing Then
            If box IsNot Nothing Then MarkErrors(box) Else MarkErrors()
            ShowNotice(MessageKind.Error, problem)
            Return
        End If
        MarkErrors()

        If _mode = UserEditorMode.Edit AndAlso _user IsNot Nothing Then
            Dim leaving As Boolean = _user.Status = UserStatuses.Active AndAlso input.Status <> UserStatuses.Active AndAlso _user.ActiveSessions > 0
            If leaving AndAlso Not frmMessage.Confirm(Me, "Save user",
                    $"{_user.Username} is logged in now. Setting the account to {input.Status} logs them out. Continue?", "Save", "Cancel") Then Return
        End If

        Dim pw As String = txtPassword.Text
        Dim mode As UserEditorMode = _mode
        Dim id As Integer = _id
        SetBusy(True, "Saving…")
        Dim failure As String = Nothing
        Dim changed As Boolean
        Try
            If mode = UserEditorMode.Add Then
                Await Task.Run(Function() UserManagementRepository.AddUser(input, pw))
                changed = True
            Else
                changed = Await Task.Run(Function() UserManagementRepository.UpdateUser(id, input))
            End If
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Saving a user failed.", ex)
            failure = Db.FriendlyMessage(ex)
        End Try
        If IsDisposed Then Return
        SetBusy(False)
        If failure IsNot Nothing Then
            ShowNotice(MessageKind.Error, failure)
            Return
        End If
        If mode = UserEditorMode.Edit AndAlso Not changed Then
            ShowNotice(MessageKind.Info, "Nothing changed.")
            Return
        End If
        _changed = True
        If mode = UserEditorMode.Add Then
            Dim copied As Boolean = TryCopy(pw)
            frmMessage.ShowSuccess(Me, "User added",
                $"{input.Username.Trim()} was added as {input.Role} ({input.Status})." & Environment.NewLine & Environment.NewLine &
                "Temporary password: " & pw & Environment.NewLine &
                If(copied, "It was copied to the clipboard. ", "") &
                "Give it to them in person; they must choose their own password at the first log-in.")
        End If
        DialogResult = DialogResult.OK
        Close()
    End Sub

    ''' <summary>Copies text to the clipboard; False when another program holds it.</summary>
    Friend Shared Function TryCopy(text As String) As Boolean
        Try
            Clipboard.SetText(text)
            Return True
        Catch ex As Runtime.InteropServices.ExternalException
            AppLog.Warn("Clipboard busy: " & ex.Message)
            Return False
        End Try
    End Function

End Class
