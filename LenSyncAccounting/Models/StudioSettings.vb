''' <summary>
''' The parts of the studio_settings row the app needs so far: the studio's own details (shown on the
''' login screen, header, reports) and the security rules. Settings (Phase 9) edits the full row.
''' </summary>
Public Class StudioSettings
    ' General
    Public Property StudioName As String = ""
    Public Property Address As String = ""
    Public Property ContactNo As String = ""
    Public Property Email As String = ""
    ''' <summary>Studio logo, or Nothing when none has been uploaded. Owned by this object.</summary>
    Public Property Logo As Image

    ' User and access
    Public Property PasswordMinLength As Integer = 8
    Public Property PasswordRequireUppercase As Boolean = True
    Public Property PasswordRequireNumber As Boolean = True
    Public Property PasswordRequireSymbol As Boolean
    Public Property MaxFailedLogins As Integer = 5
    Public Property AutoLogoutMinutes As Integer = 15
    Public Property OtpExpiryMinutes As Integer = 10

    ''' <summary>Defaults used when the settings row can't be read (same values as the schema defaults).</summary>
    Public Shared Function Defaults() As StudioSettings
        Return New StudioSettings()
    End Function

    Public Function GetPasswordPolicy() As PasswordPolicy
        Return New PasswordPolicy(PasswordMinLength, PasswordRequireUppercase, PasswordRequireNumber, PasswordRequireSymbol)
    End Function
End Class
