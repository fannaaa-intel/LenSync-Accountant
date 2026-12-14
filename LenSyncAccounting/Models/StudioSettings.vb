''' <summary>
''' The studio_settings row (id = 1). SettingsRepository.GetStudioSettings fills the parts every user needs
''' (studio details, formats, security rules, dashboard toggles); GetAll (administrators, Settings screen)
''' fills everything. The SMTP password is never loaded into this object: only whether one is stored.
''' </summary>
Public Class StudioSettings
    ' General
    Public Property StudioName As String = ""
    Public Property BusinessDescription As String = ""
    Public Property OwnerName As String = ""
    Public Property Address As String = ""
    Public Property ContactNo As String = ""
    Public Property Email As String = ""
    Public Property Tin As String = ""
    ''' <summary>Studio logo, or Nothing when none has been uploaded. Owned by this object.</summary>
    Public Property Logo As Image
    ''' <summary>The stored logo file (PNG / JPG bytes); filled by GetAll and used by SaveGeneral.</summary>
    Public Property LogoBytes As Byte()
    Public Property LogoFileName As String = ""
    Public Property CurrencyCode As String = "PHP"
    Public Property CurrencySymbol As String = "₱"
    ''' <summary>"MM/dd/yyyy" or "dd/MM/yyyy" (SettingsRules.DateFormats).</summary>
    Public Property DateFormat As String = SettingsRules.DefaultDateFormat
    ''' <summary>"12h" or "24h".</summary>
    Public Property TimeFormat As String = SettingsRules.DefaultTimeFormat
    Public Property SetupCompleted As Boolean

    ' Accounting. The method and the tax fields have no screen since Phase 11.2: reports always use Cash, and nothing
    ' reads the tax fields yet. The fiscal year is in Settings > General, the threshold in Fixed Assets.
    ''' <summary>"Cash" or "Accrual" (see ReportRules).</summary>
    Public Property AccountingMethod As String = "Cash"
    Public Property FiscalYearStartMonth As Integer = 1
    Public Property FiscalYearStartDay As Integer = 1
    Public Property TaxEnabled As Boolean
    Public Property TaxType As String = ""
    Public Property TaxRate As Decimal
    Public Property CapitalisationThreshold As Decimal = 10000D
    ''' <summary>Credit terms for income that Billing sends without terms (Settings > General).</summary>
    Public Property DefaultCreditTermsDays As Integer = CreditTerms.DefaultDays

    ' User and access
    Public Property PasswordMinLength As Integer = 8
    Public Property PasswordRequireUppercase As Boolean = True
    Public Property PasswordRequireNumber As Boolean = True
    Public Property PasswordRequireSymbol As Boolean
    Public Property MaxFailedLogins As Integer = 5
    Public Property OtpExpiryMinutes As Integer = 10

    ' Notifications (dashboard "Needs attention" rows)
    Public Property NotifyCustomerBalances As Boolean = True
    Public Property NotifySupplierPayables As Boolean = True
    Public Property NotifyUnverified As Boolean = True
    Public Property NotifyDuplicates As Boolean = True

    ' Email (SMTP)
    Public Property SmtpHost As String = "smtp.gmail.com"
    Public Property SmtpPort As Integer = 587
    Public Property SmtpUseSsl As Boolean = True
    Public Property SmtpUsername As String = ""
    Public Property SmtpFromName As String = ""
    Public Property SmtpFromEmail As String = ""
    ''' <summary>True when an (encrypted) SMTP password is stored. The password itself is never read into this object.</summary>
    Public Property SmtpPasswordSet As Boolean

    ' Backup
    Public Property BackupFolder As String = ""
    ''' <summary>Off, Daily, Weekly or Monthly.</summary>
    Public Property BackupSchedule As String = "Off"
    Public Property BackupTime As TimeSpan = New TimeSpan(18, 0, 0)
    Public Property MysqlBinPath As String = "C:\xampp\mysql\bin"

    Public Property UpdatedAt As DateTime?
    Public Property UpdatedByName As String = ""

    ''' <summary>Defaults used when the settings row can't be read (same values as the schema defaults).</summary>
    Public Shared Function Defaults() As StudioSettings
        Return New StudioSettings()
    End Function

    Public Function GetPasswordPolicy() As PasswordPolicy
        Return New PasswordPolicy(PasswordMinLength, PasswordRequireUppercase, PasswordRequireNumber, PasswordRequireSymbol)
    End Function

    ''' <summary>A copy without the logo image (the copy can be edited and saved; LogoBytes is shared, it is never changed in place).</summary>
    Public Function CloneWithoutImage() As StudioSettings
        Dim c As StudioSettings = DirectCast(MemberwiseClone(), StudioSettings)
        c.Logo = Nothing
        Return c
    End Function
End Class
