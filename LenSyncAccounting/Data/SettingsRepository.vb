Imports System.IO
Imports MySql.Data.MySqlClient

''' <summary>
''' The single studio_settings row (id = 1). GetStudioSettings is for everyone (login screen, header, password
''' rules, dashboard toggles); GetAll and every Save are for the administrator only (Session + database check),
''' run in one transaction and write one audit_log row with only the fields that changed (old → new). Secrets
''' never reach the audit log: the SMTP password is logged as "set" / "not set" / "changed", the logo by name and size.
''' </summary>
Public NotInheritable Class SettingsRepository

    Private Sub New()
    End Sub

#Region "Reading"

    Private Const SelectSql As String =
        "SELECT s.studio_name, s.business_description, s.owner_name, s.address, s.contact_no, s.email, s.tin, s.logo, s.logo_file_name, " &
        "       s.currency_code, s.currency_symbol, s.date_format, s.time_format, s.setup_completed, " &
        "       s.accounting_method, s.fiscal_year_start_month, s.fiscal_year_start_day, s.tax_enabled, s.tax_type, s.tax_rate, s.capitalisation_threshold, s.default_credit_terms_days, " &
        "       s.password_min_length, s.password_require_uppercase, s.password_require_number, s.password_require_symbol, " &
        "       s.max_failed_logins, s.otp_expiry_minutes, " &
        "       s.notify_customer_balances, s.notify_supplier_payables, s.notify_unverified, s.notify_duplicates, " &
        "       s.smtp_host, s.smtp_port, s.smtp_use_ssl, s.smtp_username, s.smtp_from_name, s.smtp_from_email, " &
        "       (s.smtp_password_protected IS NOT NULL AND s.smtp_password_protected <> '') AS smtp_password_set, " &
        "       s.backup_folder, s.backup_schedule, s.backup_time, s.mysql_bin_path, s.updated_at, COALESCE(u.full_name, '') AS updated_by_name " &
        "FROM studio_settings s LEFT JOIN users u ON u.id = s.updated_by WHERE s.id = 1"

    ''' <summary>The studio's details, formats, security rules and dashboard toggles. Falls back to schema defaults if the row is missing.</summary>
    Public Shared Function GetStudioSettings() As StudioSettings
        Return Read(keepLogoBytes:=False)
    End Function

    ''' <summary>Everything Settings shows (administrators only). The SMTP password is not read, only whether one is stored.</summary>
    Public Shared Function GetAll() As StudioSettings
        SettingsGuard.RequireAdminNow("open Settings")
        Return Read(keepLogoBytes:=True)
    End Function

    Private Shared Function Read(keepLogoBytes As Boolean) As StudioSettings
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(SelectSql, conn)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return StudioSettings.Defaults()
                    Dim s As New StudioSettings With {
                        .StudioName = Text(r, "studio_name"),
                        .BusinessDescription = Text(r, "business_description"),
                        .OwnerName = Text(r, "owner_name"),
                        .Address = Text(r, "address"),
                        .ContactNo = Text(r, "contact_no"),
                        .Email = Text(r, "email"),
                        .Tin = Text(r, "tin"),
                        .LogoFileName = Text(r, "logo_file_name"),
                        .CurrencyCode = Text(r, "currency_code"),
                        .CurrencySymbol = Text(r, "currency_symbol"),
                        .DateFormat = Text(r, "date_format"),
                        .TimeFormat = Text(r, "time_format"),
                        .SetupCompleted = Convert.ToBoolean(r("setup_completed")),
                        .AccountingMethod = Text(r, "accounting_method"),
                        .FiscalYearStartMonth = Convert.ToInt32(r("fiscal_year_start_month")),
                        .FiscalYearStartDay = Convert.ToInt32(r("fiscal_year_start_day")),
                        .TaxEnabled = Convert.ToBoolean(r("tax_enabled")),
                        .TaxType = Text(r, "tax_type"),
                        .TaxRate = Convert.ToDecimal(r("tax_rate")),
                        .CapitalisationThreshold = Convert.ToDecimal(r("capitalisation_threshold")),
                        .DefaultCreditTermsDays = Convert.ToInt32(r("default_credit_terms_days")),
                        .PasswordMinLength = Convert.ToInt32(r("password_min_length")),
                        .PasswordRequireUppercase = Convert.ToBoolean(r("password_require_uppercase")),
                        .PasswordRequireNumber = Convert.ToBoolean(r("password_require_number")),
                        .PasswordRequireSymbol = Convert.ToBoolean(r("password_require_symbol")),
                        .MaxFailedLogins = Convert.ToInt32(r("max_failed_logins")),
                        .OtpExpiryMinutes = Convert.ToInt32(r("otp_expiry_minutes")),
                        .NotifyCustomerBalances = Convert.ToBoolean(r("notify_customer_balances")),
                        .NotifySupplierPayables = Convert.ToBoolean(r("notify_supplier_payables")),
                        .NotifyUnverified = Convert.ToBoolean(r("notify_unverified")),
                        .NotifyDuplicates = Convert.ToBoolean(r("notify_duplicates")),
                        .SmtpHost = Text(r, "smtp_host"),
                        .SmtpPort = Convert.ToInt32(r("smtp_port")),
                        .SmtpUseSsl = Convert.ToBoolean(r("smtp_use_ssl")),
                        .SmtpUsername = Text(r, "smtp_username"),
                        .SmtpFromName = Text(r, "smtp_from_name"),
                        .SmtpFromEmail = Text(r, "smtp_from_email"),
                        .SmtpPasswordSet = Convert.ToInt32(r("smtp_password_set")) = 1,
                        .BackupFolder = Text(r, "backup_folder"),
                        .BackupSchedule = Text(r, "backup_schedule"),
                        .BackupTime = DirectCast(r("backup_time"), TimeSpan),
                        .MysqlBinPath = Text(r, "mysql_bin_path"),
                        .UpdatedAt = Convert.ToDateTime(r("updated_at")),
                        .UpdatedByName = Text(r, "updated_by_name")
                    }
                    Dim logoOrdinal As Integer = r.GetOrdinal("logo")
                    If Not r.IsDBNull(logoOrdinal) Then
                        Dim bytes As Byte() = CType(r(logoOrdinal), Byte())
                        s.Logo = ToImage(bytes)
                        If keepLogoBytes Then s.LogoBytes = bytes
                    End If
                    Return s
                End Using
            End Using
        End Using
    End Function

    ''' <summary>
    ''' The SMTP settings with the decrypted password, for EmailService only (never shown, never logged).
    ''' Nothing when the row can't be read. Password = "" when none is stored or it can't be decrypted on this PC.
    ''' </summary>
    Friend Shared Function ReadSmtp() As SmtpSettings
        Try
            Using conn = Db.GetConnection()
                Using cmd As New MySqlCommand(
                    "SELECT smtp_host, smtp_port, smtp_use_ssl, smtp_username, smtp_password_protected, smtp_from_name, smtp_from_email, studio_name " &
                    "FROM studio_settings WHERE id = 1", conn)
                    Using r = cmd.ExecuteReader()
                        If Not r.Read() Then Return Nothing
                        Return New SmtpSettings With {
                            .Host = Text(r, "smtp_host"),
                            .Port = Convert.ToInt32(r("smtp_port")),
                            .UseSsl = Convert.ToBoolean(r("smtp_use_ssl")),
                            .UserName = Text(r, "smtp_username"),
                            .Password = If(SecretProtector.Unprotect(Text(r, "smtp_password_protected")), ""),
                            .FromName = Text(r, "smtp_from_name"),
                            .FromEmail = Text(r, "smtp_from_email"),
                            .StudioName = Text(r, "studio_name")}
                    End Using
                End Using
            End Using
        Catch ex As Exception
            AppLog.Warn("Email settings could not be read from the database: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Shared Function Text(r As MySqlDataReader, column As String) As String
        Dim i As Integer = r.GetOrdinal(column)
        Return If(r.IsDBNull(i), "", Convert.ToString(r.GetValue(i)))
    End Function

    ''' <summary>Decodes the stored logo; a damaged image is skipped (logged) instead of breaking the screen.</summary>
    Friend Shared Function ToImage(bytes As Byte()) As Image
        If bytes Is Nothing OrElse bytes.Length = 0 Then Return Nothing
        Try
            ' Image.FromStream needs its stream for the image's lifetime; copying into a Bitmap releases it.
            Using ms As New MemoryStream(bytes)
                Using img As Image = Image.FromStream(ms)
                    Return New Bitmap(img)
                End Using
            End Using
        Catch ex As Exception
            AppLog.Warn("The studio logo in studio_settings could not be read: " & ex.Message)
            Return Nothing
        End Try
    End Function

#End Region

#Region "Saving"

    ''' <summary>
    ''' Settings > General. logoChanged: True when the administrator picked a new logo (s.LogoBytes) or removed it
    ''' (s.LogoBytes = Nothing). Includes the fiscal year start and the default credit terms. Also marks the first-run setup as completed. Returns the number of fields changed.
    ''' </summary>
    Public Shared Function SaveGeneral(s As StudioSettings, logoChanged As Boolean) As Integer
        SettingsGuard.RequireAdmin("change the studio details")
        Fail(SettingsRules.GeneralProblem(s))
        If logoChanged AndAlso s.LogoBytes IsNot Nothing Then Fail(SettingsRules.LogoProblem(s.LogoBytes))
        Dim cols As New List(Of SettingValue) From {
            New SettingValue("studio_name", s.StudioName.Trim()),
            Opt("business_description", s.BusinessDescription),
            Opt("owner_name", s.OwnerName),
            Opt("address", s.Address),
            Opt("contact_no", s.ContactNo),
            Opt("email", s.Email),
            Opt("tin", s.Tin),
            New SettingValue("date_format", s.DateFormat),
            New SettingValue("time_format", s.TimeFormat),
            New SettingValue("fiscal_year_start_month", s.FiscalYearStartMonth),
            New SettingValue("fiscal_year_start_day", s.FiscalYearStartDay),
            New SettingValue("default_credit_terms_days", s.DefaultCreditTermsDays),
            New SettingValue("setup_completed", True) With {.Silent = True}}
        If logoChanged Then
            Dim bytes As Byte() = If(s.LogoBytes IsNot Nothing AndAlso s.LogoBytes.Length > 0, s.LogoBytes, Nothing)
            Dim name As String = If(bytes Is Nothing, Nothing, NullIfEmpty(Path.GetFileName(If(s.LogoFileName, "logo"))))
            cols.Add(New SettingValue("logo", bytes) With {.Kind = AuditKind.Logo})
            cols.Add(New SettingValue("logo_file_name", If(name IsNot Nothing AndAlso name.Length > 255, name.Substring(name.Length - 255), name)))
        End If
        Return SaveGroup("General", cols)
    End Function

    ''' <summary>Fixed Assets > Threshold: equipment at or above this amount can be capitalised.</summary>
    Public Shared Function SaveEquipmentThreshold(threshold As Decimal) As Integer
        SettingsGuard.RequireAdmin("change the capitalisation threshold")
        Fail(SettingsRules.ThresholdProblem(threshold))
        Return SaveGroup("Equipment threshold", New List(Of SettingValue) From {
            New SettingValue("capitalisation_threshold", threshold)}, "Fixed Assets")
    End Function

    ''' <summary>Settings > User &amp; Access: password rules, failed log-ins, reset-code expiry.</summary>
    Public Shared Function SaveAccess(s As StudioSettings) As Integer
        SettingsGuard.RequireAdmin("change the password and access rules")
        Fail(SettingsRules.AccessProblem(s))
        Return SaveGroup("User & Access", New List(Of SettingValue) From {
            New SettingValue("password_min_length", s.PasswordMinLength),
            New SettingValue("password_require_uppercase", s.PasswordRequireUppercase),
            New SettingValue("password_require_number", s.PasswordRequireNumber),
            New SettingValue("password_require_symbol", s.PasswordRequireSymbol),
            New SettingValue("max_failed_logins", s.MaxFailedLogins),
            New SettingValue("otp_expiry_minutes", s.OtpExpiryMinutes)})
    End Function

    ''' <summary>Settings > Notifications: which dashboard "Needs attention" alerts show.</summary>
    Public Shared Function SaveNotifications(s As StudioSettings) As Integer
        SettingsGuard.RequireAdmin("change the notifications")
        Return SaveGroup("Notifications", New List(Of SettingValue) From {
            New SettingValue("notify_customer_balances", s.NotifyCustomerBalances),
            New SettingValue("notify_supplier_payables", s.NotifySupplierPayables),
            New SettingValue("notify_unverified", s.NotifyUnverified),
            New SettingValue("notify_duplicates", s.NotifyDuplicates)})
    End Function

    ''' <summary>
    ''' Settings > Email. newPassword: Nothing = keep the stored password, "" = remove it, text = store it
    ''' (encrypted with DPAPI). The password never appears in the audit log.
    ''' </summary>
    Public Shared Function SaveEmail(s As StudioSettings, newPassword As String) As Integer
        SettingsGuard.RequireAdmin("change the email settings")
        If newPassword IsNot Nothing Then
            newPassword = newPassword.Trim()
            ' Google shows app passwords in groups ("abcd efgh ijkl mnop"); the spaces aren't part of it.
            If If(s.SmtpHost, "").Trim().EndsWith("gmail.com", StringComparison.OrdinalIgnoreCase) Then newPassword = newPassword.Replace(" ", "")
        End If
        Fail(SettingsRules.EmailProblem(s, newPassword))
        Dim cols As New List(Of SettingValue) From {
            Opt("smtp_host", s.SmtpHost),
            New SettingValue("smtp_port", s.SmtpPort),
            New SettingValue("smtp_use_ssl", s.SmtpUseSsl),
            Opt("smtp_username", s.SmtpUsername),
            Opt("smtp_from_name", s.SmtpFromName),
            Opt("smtp_from_email", s.SmtpFromEmail)}
        If newPassword IsNot Nothing Then
            cols.Add(New SettingValue("smtp_password_protected", If(newPassword.Length = 0, Nothing, SecretProtector.Protect(newPassword))) With {
                     .Kind = AuditKind.Secret, .AuditName = "smtp_password"})
        End If
        Return SaveGroup("Email", cols)
    End Function

    ''' <summary>Settings > Backup &amp; Restore: folder, schedule, time and the MySQL tools folder.</summary>
    Public Shared Function SaveBackupSettings(s As StudioSettings) As Integer
        SettingsGuard.RequireAdmin("change the backup settings")
        Fail(SettingsRules.BackupProblem(s))
        Return SaveGroup("Backup", New List(Of SettingValue) From {
            Opt("backup_folder", s.BackupFolder),
            New SettingValue("backup_schedule", s.BackupSchedule),
            New SettingValue("backup_time", New TimeSpan(s.BackupTime.Hours, s.BackupTime.Minutes, 0)),
            New SettingValue("mysql_bin_path", s.MysqlBinPath.Trim())})
    End Function

    Private Shared Sub Fail(problem As String)
        If problem IsNot Nothing Then Throw New SettingsActionException(problem)
    End Sub

    Private Shared Function NullIfEmpty(text As String) As String
        Dim t As String = If(text, "").Trim()
        Return If(t.Length = 0, Nothing, t)
    End Function

    ''' <summary>A nullable text column: empty text is stored as NULL.</summary>
    Private Shared Function Opt(column As String, text As String) As SettingValue
        Return New SettingValue(column, NullIfEmpty(text))
    End Function

    Private Enum AuditKind
        Plain
        Secret
        Logo
    End Enum

    ''' <summary>One column to write. Column names are fixed in this file (never user input); values are parameters.</summary>
    Private NotInheritable Class SettingValue
        Public ReadOnly Column As String
        Public ReadOnly Value As Object
        Public Kind As AuditKind = AuditKind.Plain
        Public AuditName As String
        ''' <summary>Written but not reported (setup_completed).</summary>
        Public Silent As Boolean

        Public Sub New(column As String, value As Object)
            Me.Column = column
            Me.Value = value
        End Sub
    End Class

    ''' <summary>area: the screen the group is on (first word of the audit description).</summary>
    Private Shared Function SaveGroup(group As String, cols As List(Of SettingValue), Optional area As String = "Settings") As Integer
        Using conn = Db.GetConnection()
            Using tx = conn.BeginTransaction()
                SettingsGuard.RequireAdminInDb(conn, tx)
                Using ins As New MySqlCommand("INSERT IGNORE INTO studio_settings (id, studio_name) VALUES (1, '')", conn, tx)
                    ins.ExecuteNonQuery()
                End Using
                Dim old As New Dictionary(Of String, Object)
                Using cmd As New MySqlCommand("SELECT " & String.Join(", ", cols.Select(Function(c) c.Column)) &
                                              " FROM studio_settings WHERE id = 1 FOR UPDATE", conn, tx)
                    Using r = cmd.ExecuteReader()
                        r.Read()
                        For Each c In cols
                            old(c.Column) = If(r.IsDBNull(r.GetOrdinal(c.Column)), Nothing, r(c.Column))
                        Next
                    End Using
                End Using

                Dim changed As List(Of SettingValue) = cols.Where(Function(c) Not Same(old(c.Column), c.Value)).ToList()
                Dim reported As List(Of SettingValue) = changed.Where(Function(c) Not c.Silent).ToList()
                If changed.Count = 0 Then
                    tx.Commit()
                    Return 0
                End If
                Using cmd As New MySqlCommand("UPDATE studio_settings SET " &
                                              String.Join(", ", changed.Select(Function(c, i) $"{c.Column} = @v{i}")) &
                                              ", updated_by = @me WHERE id = 1", conn, tx)
                    For i As Integer = 0 To changed.Count - 1
                        cmd.Parameters.AddWithValue("@v" & i, If(changed(i).Value, DBNull.Value))
                    Next
                    cmd.Parameters.AddWithValue("@me", Session.CurrentUser.Id)
                    cmd.ExecuteNonQuery()
                End Using

                If reported.Count > 0 Then
                    Dim oldV As New Dictionary(Of String, Object), newV As New Dictionary(Of String, Object)
                    For Each c In reported
                        Dim key As String = If(c.AuditName, c.Column)
                        Select Case c.Kind
                            Case AuditKind.Secret
                                oldV(key) = If(old(c.Column) Is Nothing, "not set", "set")
                                newV(key) = If(c.Value Is Nothing, "removed", If(old(c.Column) Is Nothing, "set", "changed"))
                            Case AuditKind.Logo
                                oldV(key) = LogoText(TryCast(old(c.Column), Byte()))
                                newV(key) = LogoText(TryCast(c.Value, Byte()))
                            Case Else
                                oldV(key) = AuditValue(old(c.Column), c.Value)
                                newV(key) = AuditValue(c.Value, c.Value)
                        End Select
                    Next
                    AuditService.Log(conn, tx, AuditService.Actions.Edit, SettingsRules.Table, 1, oldV, newV,
                                     $"{area} > {group}: {Formatters.Count(reported.Count, "field", "fields")} changed ({String.Join(", ", reported.Select(Function(c) If(c.AuditName, c.Column)))}).")
                End If
                tx.Commit()
                AppLog.Info($"{area} > {group} saved by {Session.CurrentUser.Username}: {reported.Count} field(s) changed.")
                Return reported.Count
            End Using
        End Using
    End Function

    Private Shared Function LogoText(bytes As Byte()) As String
        If bytes Is Nothing OrElse bytes.Length = 0 Then Return "none"
        Return "image " & AttachmentService.SizeText(bytes.Length)
    End Function

    ''' <summary>Database values as the audit log shows them: tinyint → true/false when the new value is a Boolean, times as HH:mm.</summary>
    Private Shared Function AuditValue(v As Object, typeHint As Object) As Object
        If v Is Nothing Then Return Nothing
        If TypeOf typeHint Is Boolean AndAlso Not TypeOf v Is Boolean Then Return Convert.ToInt32(v) <> 0
        If TypeOf v Is TimeSpan Then Return DirectCast(v, TimeSpan).ToString("hh\:mm")
        If TypeOf v Is SByte OrElse TypeOf v Is Byte OrElse TypeOf v Is Short OrElse TypeOf v Is UShort Then Return Convert.ToInt32(v)
        Return v
    End Function

    ''' <summary>Old (database) value vs new value: NULL = Nothing, tinyint vs Boolean, numbers by value, bytes by content.</summary>
    Private Shared Function Same(dbValue As Object, newValue As Object) As Boolean
        If dbValue Is Nothing OrElse newValue Is Nothing Then Return dbValue Is Nothing AndAlso newValue Is Nothing
        If TypeOf newValue Is Byte() Then
            Dim a As Byte() = TryCast(dbValue, Byte())
            Return a IsNot Nothing AndAlso a.SequenceEqual(DirectCast(newValue, Byte()))
        End If
        If TypeOf newValue Is Boolean Then Return (Convert.ToInt32(dbValue) <> 0) = CBool(newValue)
        If TypeOf newValue Is Integer OrElse TypeOf newValue Is Decimal Then Return Convert.ToDecimal(dbValue) = Convert.ToDecimal(newValue)
        If TypeOf newValue Is TimeSpan Then Return TypeOf dbValue Is TimeSpan AndAlso DirectCast(dbValue, TimeSpan) = DirectCast(newValue, TimeSpan)
        Return String.Equals(Convert.ToString(dbValue), Convert.ToString(newValue), StringComparison.Ordinal)
    End Function

#End Region

End Class

''' <summary>SMTP settings for EmailService (Friend: holds the decrypted password).</summary>
Friend NotInheritable Class SmtpSettings
    Public Host As String = ""
    Public Port As Integer = 587
    Public UseSsl As Boolean = True
    Public UserName As String = ""
    Public Password As String = ""
    Public FromName As String = ""
    Public FromEmail As String = ""
    Public StudioName As String = ""
End Class
