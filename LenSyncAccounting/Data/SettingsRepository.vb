Imports System.IO
Imports MySql.Data.MySqlClient

''' <summary>Reads the single studio_settings row (id = 1). Settings screens (Phase 9) add the writes.</summary>
Public NotInheritable Class SettingsRepository

    Private Sub New()
    End Sub

    ''' <summary>The studio's details and security rules. Falls back to schema defaults if the row is missing.</summary>
    Public Shared Function GetStudioSettings() As StudioSettings
        Const sql As String =
            "SELECT studio_name, address, contact_no, email, logo, accounting_method, fiscal_year_start_month, " &
            "fiscal_year_start_day, password_min_length, password_require_uppercase, " &
            "password_require_number, password_require_symbol, max_failed_logins, auto_logout_minutes, otp_expiry_minutes " &
            "FROM studio_settings WHERE id = 1"
        Using conn = Db.GetConnection()
            Using cmd As New MySqlCommand(sql, conn)
                Using r = cmd.ExecuteReader()
                    If Not r.Read() Then Return StudioSettings.Defaults()
                    Dim s As New StudioSettings With {
                        .StudioName = TextOrEmpty(r, "studio_name"),
                        .Address = TextOrEmpty(r, "address"),
                        .ContactNo = TextOrEmpty(r, "contact_no"),
                        .Email = TextOrEmpty(r, "email"),
                        .AccountingMethod = TextOrEmpty(r, "accounting_method"),
                        .FiscalYearStartMonth = Convert.ToInt32(r("fiscal_year_start_month")),
                        .FiscalYearStartDay = Convert.ToInt32(r("fiscal_year_start_day")),
                        .PasswordMinLength = Convert.ToInt32(r("password_min_length")),
                        .PasswordRequireUppercase = Convert.ToBoolean(r("password_require_uppercase")),
                        .PasswordRequireNumber = Convert.ToBoolean(r("password_require_number")),
                        .PasswordRequireSymbol = Convert.ToBoolean(r("password_require_symbol")),
                        .MaxFailedLogins = Convert.ToInt32(r("max_failed_logins")),
                        .AutoLogoutMinutes = Convert.ToInt32(r("auto_logout_minutes")),
                        .OtpExpiryMinutes = Convert.ToInt32(r("otp_expiry_minutes"))
                    }
                    Dim logoOrdinal As Integer = r.GetOrdinal("logo")
                    If Not r.IsDBNull(logoOrdinal) Then s.Logo = ToImage(CType(r(logoOrdinal), Byte()))
                    Return s
                End Using
            End Using
        End Using
    End Function

    Private Shared Function TextOrEmpty(r As MySqlDataReader, column As String) As String
        Dim i As Integer = r.GetOrdinal(column)
        Return If(r.IsDBNull(i), "", r.GetString(i))
    End Function

    ''' <summary>Decodes the stored logo; a damaged image is skipped (logged) instead of breaking the screen.</summary>
    Private Shared Function ToImage(bytes As Byte()) As Image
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

End Class
