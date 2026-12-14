Imports System.Globalization
Imports System.IO

''' <summary>
''' Settings > General: the studio's own details (shown on the login screen, header, reports and printouts), its
''' logo (PNG / JPG up to 1 MB, stored in studio_settings.logo), the date / time formats, the default credit
''' terms and the fiscal year start.
''' </summary>
Public Class ucSettingsGeneral
    Inherits SettingsPanelBase

    Private ReadOnly txtName As RoundedTextBox = NewBox("e.g. Lumen Photo Studio", 150)
    Private ReadOnly txtOwner As RoundedTextBox = NewBox("Owner's full name", 120)
    Private ReadOnly txtDescription As RoundedTextBox = NewBox("e.g. Portraits, events and ID photos", 255)
    Private ReadOnly txtAddress As RoundedTextBox = NewBox("Street, barangay, town", 255)
    Private ReadOnly txtContact As RoundedTextBox = NewBox("e.g. 0917 123 4567", 50)
    Private ReadOnly txtEmail As RoundedTextBox = NewBox("studio@example.com", 150)
    Private ReadOnly txtTin As RoundedTextBox = NewBox("123-456-789-000", 20)
    Private ReadOnly cboDate As RoundedDropDown = NewDropDown(SettingsRules.DateFormats.Select(AddressOf SettingsRules.DateFormatLabel).ToArray())
    Private ReadOnly cboTime As RoundedDropDown = NewDropDown(SettingsRules.TimeFormats.Select(AddressOf SettingsRules.TimeFormatLabel).ToArray())
    Private ReadOnly lblPreview As Label
    Private ReadOnly picLogo As New LogoPreview()
    Private ReadOnly btnUpload As RoundedButton = NewButton("Upload logo…", RoundedButtonStyle.Secondary, Icons.Upload)
    Private ReadOnly btnRemoveLogo As RoundedButton = NewButton("Remove", RoundedButtonStyle.Secondary)
    Private ReadOnly lblLogoInfo As Label
    Private ReadOnly txtTerms As RoundedTextBox = NewBox("30", 3)
    Private ReadOnly cboFyMonth As RoundedDropDown = NewDropDown(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames.Take(12).ToArray())
    Private ReadOnly cboFyDay As RoundedDropDown = NewDropDown(Enumerable.Range(1, 31).Select(Function(d) d.ToString(CultureInfo.InvariantCulture)).ToArray())
    Private ReadOnly btnSave As RoundedButton = NewButton("Save changes", RoundedButtonStyle.Primary)
    Private ReadOnly ntc As New NoticeBar()

    Private _settings As StudioSettings
    Private _logoBytes As Byte()
    Private _logoName As String = ""
    Private _logoChanged As Boolean
    Private Const NoLogoText As String = "No logo uploaded: the studio's name is shown instead."

    Public Sub New()
        Dim details As SettingsCard = AddCard("Studio details", "Shown on the login screen, the window header, reports and printouts.")
        details.AddField("Studio Name", txtName)
        details.AddField("Owner", txtOwner)
        details.AddField("Business Description", txtDescription, half:=False)
        details.AddField("Address", txtAddress, half:=False)
        details.AddField("Contact Number", txtContact)
        details.AddField("Email Address", txtEmail)
        details.AddField("TIN (optional)", txtTin)

        Dim logo As SettingsCard = AddCard("Logo", "PNG or JPG, up to 1 MB. Used on the login screen, the sidebar, reports and printouts.")
        logo.AddFull(picLogo, Function(w) UiHelper.Dpi(120))
        lblLogoInfo = logo.AddHint(NoLogoText)
        logo.AddButtons(True, btnUpload, btnRemoveLogo)
        AddHandler btnUpload.Click, Sub(s, e) PickLogo()
        AddHandler btnRemoveLogo.Click, Sub(s, e) RemoveLogo()

        Dim formats As SettingsCard = AddCard("Date and time", "How dates and times appear in exports, backups and System Information.")
        formats.AddField("Date Format", cboDate)
        formats.AddField("Time Format", cboTime)
        lblPreview = formats.AddHint("")
        AddHandler cboDate.SelectedIndexChanged, Sub(s, e) UpdatePreview()
        AddHandler cboTime.SelectedIndexChanged, Sub(s, e) UpdatePreview()

        Dim terms As SettingsCard = AddCard("Credit terms", "How long customers have to pay an invoice.")
        terms.AddField("Default credit terms (days)", txtTerms)
        terms.AddHint("Used for income that arrives from the Billing System without its own terms: 30 means n/30, 0 means due on receipt. " &
                      "Changing it affects new invoices only.")

        Dim fiscal As SettingsCard = AddCard("Fiscal year", "When the studio's year starts.")
        fiscal.AddField("Fiscal Year Starts (Month)", cboFyMonth)
        fiscal.AddField("Day", cboFyDay)
        fiscal.AddHint("Financial Reports' ""This fiscal year"" range and the dashboard's year use this start date.")
        AddHandler cboFyMonth.SelectedIndexChanged, Sub(s, e) LimitFiscalDay()
        fiscal.AddNotice(ntc)
        fiscal.AddButtons(False, btnSave)
        AddHandler btnSave.Click, Sub(s, e) Save()
        UpdatePreview()
    End Sub

    ''' <summary>The settings as loaded (tests and the render tool).</summary>
    Public ReadOnly Property Settings As StudioSettings
        Get
            Return _settings
        End Get
    End Property

    Public Overrides Async Sub LoadData()
        Dim s As StudioSettings = Nothing
        Dim failure As String = Await Run(Sub() s = SettingsRepository.GetAll())
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            MarkLoaded()
            Return
        End If
        _settings = s
        txtName.Text = s.StudioName
        txtOwner.Text = s.OwnerName
        txtDescription.Text = s.BusinessDescription
        txtAddress.Text = s.Address
        txtContact.Text = s.ContactNo
        txtEmail.Text = s.Email
        txtTin.Text = s.Tin
        cboDate.SelectedIndex = Math.Max(0, Array.IndexOf(SettingsRules.DateFormats, s.DateFormat))
        cboTime.SelectedIndex = Math.Max(0, Array.IndexOf(SettingsRules.TimeFormats, s.TimeFormat))
        txtTerms.Text = s.DefaultCreditTermsDays.ToString(CultureInfo.InvariantCulture)
        cboFyMonth.SelectedIndex = s.FiscalYearStartMonth - 1
        LimitFiscalDay()
        cboFyDay.SelectedIndex = Math.Min(s.FiscalYearStartDay, cboFyDay.Items.Length) - 1
        _logoBytes = s.LogoBytes
        _logoName = s.LogoFileName
        _logoChanged = False
        ShowLogo()
        s.Logo?.Dispose()
        s.Logo = Nothing
        If Not s.SetupCompleted Then Notify(ntc, MessageKind.Info, "First-time setup: check the studio details and click Save changes.")
        MarkLoaded()
    End Sub

    Private Sub UpdatePreview()
        Dim d As String = SettingsRules.DateFormats(Math.Max(0, cboDate.SelectedIndex))
        Dim t As String = If(cboTime.SelectedIndex = 1, "HH:mm", "h:mm tt")
        lblPreview.Text = "Example: " & DateTime.Now.ToString(d & " " & t, Formatters.Culture)
    End Sub

    Private Sub LimitFiscalDay()
        Dim m As Integer = cboFyMonth.SelectedIndex + 1
        Dim maxDay As Integer = SettingsRules.MaxFiscalDay(m)
        Dim keep As Integer = cboFyDay.SelectedIndex
        cboFyDay.Items = Enumerable.Range(1, maxDay).Select(Function(d) d.ToString(CultureInfo.InvariantCulture)).ToArray()
        cboFyDay.SelectedIndex = Math.Max(0, Math.Min(keep, maxDay - 1))
    End Sub

    Private Sub ShowLogo()
        picLogo.SetImage(_logoBytes)
        btnRemoveLogo.Visible = _logoBytes IsNot Nothing
        lblLogoInfo.Text = If(_logoBytes Is Nothing, NoLogoText,
                              $"{If(_logoName.Length > 0, _logoName, "Logo")} · {AttachmentService.SizeText(_logoBytes.Length)}" &
                              If(_logoChanged, " · not saved yet", ""))
        RelayoutCards()
    End Sub

    Private Sub PickLogo()
        Using dlg As New OpenFileDialog With {.Filter = SettingsRules.LogoFilter, .Title = "Choose the studio logo"}
            If dlg.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            Dim info As New FileInfo(dlg.FileName)
            If info.Length > SettingsRules.MaxLogoBytes Then
                Notify(ntc, MessageKind.Error, $"The logo is {AttachmentService.SizeText(info.Length)}; the limit is 1 MB. Save a smaller image and try again.")
                Return
            End If
            Dim bytes As Byte() = File.ReadAllBytes(dlg.FileName)
            Dim problem As String = SettingsRules.LogoProblem(bytes)
            If problem IsNot Nothing Then
                Notify(ntc, MessageKind.Error, problem)
                Return
            End If
            _logoBytes = bytes
            _logoName = Path.GetFileName(dlg.FileName)
            _logoChanged = True
            HideNotice(ntc)
            ShowLogo()
        End Using
    End Sub

    Private Sub RemoveLogo()
        _logoBytes = Nothing
        _logoName = ""
        _logoChanged = True
        ShowLogo()
    End Sub

    Private Async Sub Save()
        If _settings Is Nothing OrElse IsBusy Then Return
        HideNotice(ntc)
        Dim s As StudioSettings = _settings.CloneWithoutImage()
        s.StudioName = txtName.Text.Trim()
        s.OwnerName = txtOwner.Text.Trim()
        s.BusinessDescription = txtDescription.Text.Trim()
        s.Address = txtAddress.Text.Trim()
        s.ContactNo = txtContact.Text.Trim()
        s.Email = txtEmail.Text.Trim()
        s.Tin = txtTin.Text.Trim()
        s.DateFormat = SettingsRules.DateFormats(Math.Max(0, cboDate.SelectedIndex))
        s.TimeFormat = SettingsRules.TimeFormats(Math.Max(0, cboTime.SelectedIndex))
        s.FiscalYearStartMonth = cboFyMonth.SelectedIndex + 1
        s.FiscalYearStartDay = cboFyDay.SelectedIndex + 1
        Dim days As Integer? = Nothing
        s.DefaultCreditTermsDays = If(CreditTerms.TryParse(txtTerms.Text, days) AndAlso days.HasValue, days.Value, -1)   ' -1: GeneralProblem says what to type
        s.LogoBytes = _logoBytes
        s.LogoFileName = _logoName
        For Each t In {txtName, txtContact, txtEmail, txtTin, txtTerms}
            t.HasError = False
        Next
        Dim problem As String = SettingsRules.GeneralProblem(s)
        If problem IsNot Nothing Then
            Dim box As RoundedTextBox = If(problem.Contains("studio's name") OrElse problem.Contains("studio name"), txtName,
                                        If(problem.Contains("contact"), txtContact, If(problem.Contains("TIN"), txtTin, If(problem.Contains("email"), txtEmail, Nothing))))
            If problem = SettingsRules.DefaultTermsProblem Then box = txtTerms
            If box IsNot Nothing Then
                box.HasError = True
                box.Focus()
            End If
            Notify(ntc, MessageKind.Error, problem)
            Return
        End If
        Dim changed As Integer
        Dim logoChanged As Boolean = _logoChanged
        Dim failure As String = Await Run(Sub() changed = SettingsRepository.SaveGeneral(s, logoChanged))
        If IsDisposed Then Return
        If failure IsNot Nothing Then
            Notify(ntc, MessageKind.Error, failure)
            Return
        End If
        _settings = s
        _logoChanged = False
        ShowLogo()
        Notify(ntc, MessageKind.Success, If(changed = 0, "Nothing to save: no changes.", $"Saved: {Formatters.Count(changed, "field", "fields")} changed."))
        RaiseSaved()
    End Sub

    ''' <summary>A bordered box that shows the logo letter-boxed (empty when there is none).</summary>
    Private NotInheritable Class LogoPreview
        Inherits Control

        Private _image As Image

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            BackColor = UiTheme.White
        End Sub

        Public Sub SetImage(bytes As Byte())
            _image?.Dispose()
            _image = SettingsRepository.ToImage(bytes)
            Invalidate()
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.Clear(UiTheme.White)
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
            Dim box As New Rectangle(0, 0, Math.Min(Width, Height) - 1, Height - 1)
            Using path = UiHelper.RoundedRect(box, UiHelper.Dpi(12.0F))
                Using b As New SolidBrush(UiTheme.PageBackground)
                    g.FillPath(b, path)
                End Using
                Using p As New Pen(UiTheme.CardBorder)
                    g.DrawPath(p, path)
                End Using
            End Using
            If _image Is Nothing Then Return
            Dim inner As Rectangle = Rectangle.Inflate(box, -UiHelper.Dpi(10), -UiHelper.Dpi(10))
            Dim scale As Single = Math.Min(inner.Width / CSng(_image.Width), inner.Height / CSng(_image.Height))
            Dim w As Integer = CInt(_image.Width * scale), h As Integer = CInt(_image.Height * scale)
            g.DrawImage(_image, inner.X + (inner.Width - w) \ 2, inner.Y + (inner.Height - h) \ 2, w, h)
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then _image?.Dispose()
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Class
