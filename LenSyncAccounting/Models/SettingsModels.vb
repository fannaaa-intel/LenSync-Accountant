Imports System.Globalization
Imports System.IO

''' <summary>A refused Settings action (administrators only, invalid value, period rules, backup problems...).</summary>
Public Class SettingsActionException
    Inherits ActionRefusedException

    Public Sub New(message As String)
        MyBase.New(message)
    End Sub

End Class

''' <summary>The sections of the Settings screen, in the order of its left-hand list.</summary>
Public Enum SettingsSection
    General
    Accounting
    UserAccess
    Notifications
    Email
    Backup
    AuditTrail
    SystemInfo
    MyAccount
End Enum

''' <summary>
''' The Settings validation rules (lengths, ranges, logo, categories). The screens call them to mark fields and
''' the repositories call them again before writing, so a value the database would refuse never gets that far.
''' Each Problem function returns Nothing when everything is fine, otherwise a sentence for the user.
''' </summary>
Public NotInheritable Class SettingsRules

    Private Sub New()
    End Sub

    Public Const Table As String = "studio_settings"
    Public Const DefaultDateFormat As String = "MM/dd/yyyy"
    Public Const DefaultTimeFormat As String = "12h"
    Public Shared ReadOnly DateFormats As String() = {"MM/dd/yyyy", "dd/MM/yyyy"}
    Public Shared ReadOnly TimeFormats As String() = {"12h", "24h"}
    Public Shared ReadOnly Methods As String() = {"Cash", "Accrual"}
    Public Shared ReadOnly Schedules As String() = {"Off", "Daily", "Weekly", "Monthly"}
    Public Shared ReadOnly AppliesTo As String() = {"Operating", "Inventory", "Both"}
    Public Const MaxLogoBytes As Integer = 1024 * 1024
    Public Const LogoFilter As String = "Logo image (PNG or JPG)|*.png;*.jpg;*.jpeg"
    Public Const MinReopenReason As Integer = 5

    Public Shared Function SectionTitle(s As SettingsSection) As String
        Select Case s
            Case SettingsSection.General : Return "General"
            Case SettingsSection.Accounting : Return "Accounting"
            Case SettingsSection.UserAccess : Return "User & Access"
            Case SettingsSection.Notifications : Return "Notifications"
            Case SettingsSection.Email : Return "Email (SMTP)"
            Case SettingsSection.Backup : Return "Backup & Restore"
            Case SettingsSection.AuditTrail : Return "Audit Trail"
            Case SettingsSection.SystemInfo : Return "System Information"
            Case Else : Return "My Account"
        End Select
    End Function

    ''' <summary>"My Account" → SettingsSection.MyAccount (frmMain's context string); Nothing when it isn't a section.</summary>
    Public Shared Function ParseSection(text As String) As SettingsSection?
        If String.IsNullOrWhiteSpace(text) Then Return Nothing
        Dim t As String = text.Trim()
        For Each s As SettingsSection In [Enum].GetValues(GetType(SettingsSection))
            If String.Equals(SectionTitle(s), t, StringComparison.OrdinalIgnoreCase) OrElse
               String.Equals(s.ToString(), t, StringComparison.OrdinalIgnoreCase) Then Return s
        Next
        Return Nothing
    End Function

    ''' <summary>"Date format" example for the drop-down: "12/31/2026  (MM/dd/yyyy)".</summary>
    Public Shared Function DateFormatLabel(format As String) As String
        Return New Date(2026, 12, 31).ToString(format, CultureInfo.InvariantCulture) & "  (" & format & ")"
    End Function

    Public Shared Function TimeFormatLabel(format As String) As String
        Return If(format = "24h", "17:30  (24-hour)", "5:30 PM  (12-hour)")
    End Function

    Private Shared Function TooLong(value As String, max As Integer, caption As String) As String
        If If(value, "").Trim().Length > max Then Return $"{caption} can be at most {max} characters."
        Return Nothing
    End Function

    Public Shared Function GeneralProblem(s As StudioSettings) As String
        Dim name As String = If(s.StudioName, "").Trim()
        If name.Length < 2 Then Return "Enter the studio's name (at least 2 characters)."
        Dim p As String = If(TooLong(name, 150, "The studio name"), If(TooLong(s.BusinessDescription, 255, "The business description"),
                          If(TooLong(s.OwnerName, 120, "The owner's name"), If(TooLong(s.Address, 255, "The address"),
                          If(TooLong(s.ContactNo, 50, "The contact number"), TooLong(s.Email, 150, "The email address"))))))
        If p IsNot Nothing Then Return p
        If If(s.ContactNo, "").Trim().Length > 0 AndAlso Not UserRules.IsValidContact(s.ContactNo) Then
            Return "Enter a contact number of at least 7 digits (digits, spaces, + - ( )), or leave it empty."
        End If
        If If(s.Email, "").Trim().Length > 0 AndAlso Not Validators.IsValidEmail(s.Email) Then
            Return "Enter a valid email address, or leave it empty."
        End If
        If Not IsValidTin(s.Tin) Then Return "Enter the TIN as digits with optional dashes (for example 123-456-789-000), or leave it empty."
        If Not DateFormats.Contains(s.DateFormat) Then Return "Choose a date format."
        If Not TimeFormats.Contains(s.TimeFormat) Then Return "Choose a time format."
        Return Nothing
    End Function

    ''' <summary>Empty, or 9 to 14 digits with optional dashes / spaces (BIR TIN with branch code).</summary>
    Public Shared Function IsValidTin(tin As String) As Boolean
        Dim t As String = If(tin, "").Trim()
        If t.Length = 0 Then Return True
        If t.Length > 20 Then Return False
        Dim digits As Integer = 0
        For Each c As Char In t
            If Char.IsDigit(c) Then
                digits += 1
            ElseIf c <> "-"c AndAlso c <> " "c Then
                Return False
            End If
        Next
        Return digits >= 9 AndAlso digits <= 14
    End Function

    ''' <summary>Logo bytes: PNG or JPG (checked by content, not by name), at most 1 MB, and a readable image.</summary>
    Public Shared Function LogoProblem(bytes As Byte()) As String
        If bytes Is Nothing OrElse bytes.Length = 0 Then Return "The logo file is empty."
        If bytes.Length > MaxLogoBytes Then Return $"The logo is {AttachmentService.SizeText(bytes.Length)}; the limit is 1 MB. Save a smaller image and try again."
        Dim png As Boolean = bytes.Length > 8 AndAlso bytes(0) = &H89 AndAlso bytes(1) = &H50 AndAlso bytes(2) = &H4E AndAlso bytes(3) = &H47
        Dim jpg As Boolean = bytes.Length > 3 AndAlso bytes(0) = &HFF AndAlso bytes(1) = &HD8 AndAlso bytes(2) = &HFF
        If Not png AndAlso Not jpg Then Return "The logo must be a PNG or JPG image."
        Try
            Using ms As New MemoryStream(bytes)
                Using img As Image = Image.FromStream(ms)
                    If img.Width < 16 OrElse img.Height < 16 Then Return "The logo is too small (at least 16 × 16 pixels)."
                End Using
            End Using
        Catch ex As ArgumentException
            Return "The logo file could not be read as an image."
        End Try
        Return Nothing
    End Function

    ''' <summary>Days in a month of a non-leap year (a fiscal year can't start on Feb 29).</summary>
    Public Shared Function MaxFiscalDay(month As Integer) As Integer
        If month < 1 OrElse month > 12 Then Return 31
        Return Date.DaysInMonth(2001, month)
    End Function

    Public Shared Function AccountingProblem(s As StudioSettings) As String
        If Not Methods.Contains(s.AccountingMethod) Then Return "Choose Cash or Accrual."
        If s.FiscalYearStartMonth < 1 OrElse s.FiscalYearStartMonth > 12 Then Return "Choose the month the fiscal year starts."
        If s.FiscalYearStartDay < 1 OrElse s.FiscalYearStartDay > MaxFiscalDay(s.FiscalYearStartMonth) Then
            Return $"The fiscal year start day must be between 1 and {MaxFiscalDay(s.FiscalYearStartMonth)} for that month."
        End If
        If s.TaxRate < 0D OrElse s.TaxRate > 100D OrElse Decimal.Round(s.TaxRate, 2) <> s.TaxRate Then Return "The tax rate must be between 0 and 100 (up to 2 decimals)."
        If s.TaxEnabled AndAlso If(s.TaxType, "").Trim().Length = 0 Then Return "Enter the tax type (for example Percentage Tax or VAT), or turn tax off."
        Dim p As String = TooLong(s.TaxType, 30, "The tax type")
        If p IsNot Nothing Then Return p
        If s.CapitalisationThreshold < 0D OrElse s.CapitalisationThreshold > 9999999999.99D Then Return "Enter a capitalisation threshold of ₱0.00 or more."
        Return Nothing
    End Function

    Public Shared Function AccessProblem(s As StudioSettings) As String
        If s.PasswordMinLength < 6 OrElse s.PasswordMinLength > 64 Then Return "The minimum password length must be between 6 and 64."
        If s.MaxFailedLogins < 1 OrElse s.MaxFailedLogins > 20 Then Return "Failed log-ins before locking must be between 1 and 20."
        If s.AutoLogoutMinutes < 0 OrElse s.AutoLogoutMinutes > 480 Then Return "Auto-logout must be between 0 (off) and 480 minutes."
        If s.OtpExpiryMinutes < 1 OrElse s.OtpExpiryMinutes > 60 Then Return "The reset code must expire after 1 to 60 minutes."
        Return Nothing
    End Function

    ''' <summary>newPassword: Nothing = keep the stored one, "" = remove it, text = the new one.</summary>
    Public Shared Function EmailProblem(s As StudioSettings, newPassword As String) As String
        Dim host As String = If(s.SmtpHost, "").Trim()
        Dim p As String = If(TooLong(host, 150, "The SMTP server"), If(TooLong(s.SmtpUsername, 150, "The user name"),
                          If(TooLong(s.SmtpFromName, 150, "The sender name"), TooLong(s.SmtpFromEmail, 150, "The sender email"))))
        If p IsNot Nothing Then Return p
        If host.Length > 0 AndAlso (host.Contains(" ") OrElse host.Contains("/")) Then Return "Enter the SMTP server as a host name, for example smtp.gmail.com."
        If s.SmtpPort < 1 OrElse s.SmtpPort > 65535 Then Return "The port must be between 1 and 65535 (587 for STARTTLS)."
        If If(s.SmtpFromEmail, "").Trim().Length > 0 AndAlso Not Validators.IsValidEmail(s.SmtpFromEmail) Then Return "Enter a valid sender email address, or leave it empty to use the user name."
        Dim willHavePassword As Boolean = If(newPassword Is Nothing, s.SmtpPasswordSet, newPassword.Length > 0)
        If willHavePassword AndAlso host.Length = 0 Then Return "Enter the SMTP server."
        If willHavePassword AndAlso If(s.SmtpUsername, "").Trim().Length = 0 Then Return "Enter the SMTP user name (usually the email address) that goes with the password."
        If newPassword IsNot Nothing AndAlso newPassword.Length > 200 Then Return "The password is too long."
        Return Nothing
    End Function

    Public Shared Function BackupProblem(s As StudioSettings) As String
        If Not Schedules.Contains(s.BackupSchedule) Then Return "Choose how often to back up."
        Dim p As String = If(TooLong(s.BackupFolder, 255, "The backup folder"), TooLong(s.MysqlBinPath, 255, "The MySQL folder"))
        If p IsNot Nothing Then Return p
        If If(s.MysqlBinPath, "").Trim().Length = 0 Then Return "Enter the folder that holds mysqldump.exe and mysql.exe (for XAMPP: C:\xampp\mysql\bin)."
        If s.BackupSchedule <> "Off" AndAlso If(s.BackupFolder, "").Trim().Length = 0 Then Return "Choose a backup folder before turning on scheduled backups."
        If s.BackupTime < TimeSpan.Zero OrElse s.BackupTime >= TimeSpan.FromDays(1) Then Return "Choose a backup time."
        For Each path In {s.BackupFolder, s.MysqlBinPath}
            If If(path, "").IndexOfAny(IO.Path.GetInvalidPathChars()) >= 0 Then Return "A folder path contains characters Windows doesn't allow."
        Next
        Return Nothing
    End Function

    Public Shared Function CategoryProblem(c As CategoryRow) As String
        Dim name As String = If(c.Name, "").Trim()
        If name.Length < 2 Then Return "Enter the category name (at least 2 characters)."
        If name.Length > 100 Then Return "The category name can be at most 100 characters."
        If If(c.Description, "").Trim().Length > 255 Then Return "The description can be at most 255 characters."
        If c.Kind = CategoryKind.Expense Then
            If Not AppliesTo.Contains(c.AppliesTo) Then Return "Choose where the category is used (Operating, Inventory or Both)."
            If c.AccountType <> LedgerTypes.CostOfServices AndAlso c.AccountType <> LedgerTypes.OperatingExpense Then
                Return "Choose the report group: Cost of Services or Operating Expenses."
            End If
        End If
        Return Nothing
    End Function

    Public Shared Function ReopenReasonProblem(reason As String) As String
        If If(reason, "").Trim().Length < MinReopenReason Then Return $"Type why the period is being reopened (at least {MinReopenReason} characters)."
        If reason.Trim().Length > 255 Then Return "The reason can be at most 255 characters."
        Return Nothing
    End Function

End Class

''' <summary>Ledger account types used by categories.</summary>
Public NotInheritable Class LedgerTypes
    Private Sub New()
    End Sub
    Public Const Revenue As String = "Revenue"
    Public Const CostOfServices As String = "Cost of Services"
    Public Const OperatingExpense As String = "Operating Expense"
End Class

Public Enum CategoryKind
    Revenue
    Expense
End Enum

''' <summary>A revenue or expense category with its ledger account (Settings > Accounting).</summary>
Public Class CategoryRow
    Public Property Kind As CategoryKind
    Public Property Id As Integer
    Public Property Name As String = ""
    Public Property Description As String = ""
    ''' <summary>Expense only: Operating, Inventory or Both.</summary>
    Public Property AppliesTo As String = "Operating"
    ''' <summary>Expense only: purchases in it may be turned into fixed assets.</summary>
    Public Property CanCapitalise As Boolean
    Public Property IsActive As Boolean = True
    Public Property SortOrder As Integer
    Public Property AccountId As Integer
    Public Property AccountCode As String = ""
    Public Property AccountName As String = ""
    ''' <summary>Revenue, Cost of Services or Operating Expense (report group).</summary>
    Public Property AccountType As String = LedgerTypes.OperatingExpense
    ''' <summary>Transactions recorded in the category (not deleted).</summary>
    Public Property UsageCount As Integer

    Public ReadOnly Property Table As String
        Get
            Return If(Kind = CategoryKind.Revenue, "revenue_categories", "expense_categories")
        End Get
    End Property
End Class

''' <summary>An accounting_periods row with the names of who closed / reopened it.</summary>
Public Class PeriodRow
    Public Property Id As Integer
    Public Property Name As String = ""
    Public Property StartDate As Date
    Public Property EndDate As Date
    Public Property Status As String = "Open"
    Public Property ClosedByName As String = ""
    Public Property ClosedAt As DateTime?
    Public Property ReopenedByName As String = ""
    Public Property ReopenedAt As DateTime?
    Public Property ReopenReason As String = ""
    Public Property Notes As String = ""

    Public ReadOnly Property IsClosed As Boolean
        Get
            Return Status = "Closed"
        End Get
    End Property
End Class

''' <summary>What is still open inside a period (shown in the Close period confirmation).</summary>
Public Class PeriodCloseCheck
    Public Property Period As PeriodRow
    Public Property UnverifiedRevenue As Integer
    Public Property UnverifiedExpenses As Integer
    Public Property UnverifiedPayments As Integer
    Public Property DraftJournals As Integer

    Public ReadOnly Property HasOpenItems As Boolean
        Get
            Return UnverifiedRevenue + UnverifiedExpenses + UnverifiedPayments + DraftJournals > 0
        End Get
    End Property

    ''' <summary>"3 unverified income records, 1 draft journal entry" or "".</summary>
    Public Function Describe() As String
        Dim parts As New List(Of String)
        If UnverifiedRevenue > 0 Then parts.Add(Formatters.Count(UnverifiedRevenue, "unverified income record", "unverified income records"))
        If UnverifiedExpenses > 0 Then parts.Add(Formatters.Count(UnverifiedExpenses, "unverified expense", "unverified expenses"))
        If UnverifiedPayments > 0 Then parts.Add(Formatters.Count(UnverifiedPayments, "unverified bill payment", "unverified bill payments"))
        If DraftJournals > 0 Then parts.Add(Formatters.Count(DraftJournals, "draft journal entry", "draft journal entries"))
        Return String.Join(", ", parts)
    End Function
End Class

''' <summary>A backup_history row.</summary>
Public Class BackupRow
    Public Property Id As Integer
    ''' <summary>Backup or Restore.</summary>
    Public Property Operation As String = "Backup"
    ''' <summary>Manual or Scheduled.</summary>
    Public Property TriggerType As String = "Manual"
    Public Property FilePath As String = ""
    Public Property FileSizeBytes As Long?
    Public Property DatabaseName As String = ""
    Public Property IncludesAttachments As Boolean
    Public Property AttachmentFiles As Integer?
    Public Property Status As String = "Success"
    Public Property Message As String = ""
    Public Property PerformedByName As String = ""
    Public Property IsDeleted As Boolean
    Public Property StartedAt As DateTime
    Public Property FinishedAt As DateTime?

    Public ReadOnly Property FileExists As Boolean
        Get
            Return Not IsDeleted AndAlso FilePath.Length > 0 AndAlso File.Exists(FilePath)
        End Get
    End Property
End Class

''' <summary>The result of a backup or restore.</summary>
Public Class BackupResult
    Public Property Ok As Boolean
    Public Property Message As String = ""
    Public Property FilePath As String = ""
    Public Property FileSizeBytes As Long
    Public Property AttachmentFiles As Integer
    ''' <summary>Rows per table as counted when the backup was taken (from the manifest).</summary>
    Public Property RowCounts As New Dictionary(Of String, Long)(StringComparer.OrdinalIgnoreCase)
    Public Property HistoryId As Integer
End Class
