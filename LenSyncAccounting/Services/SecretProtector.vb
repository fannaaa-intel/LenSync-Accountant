Imports System.Security.Cryptography
Imports System.Text

''' <summary>
''' Encrypts secrets stored in the database (the SMTP app password) with Windows DPAPI, machine scope: any
''' Windows account on THIS PC can decrypt it, another PC can't (after restoring a backup on a new PC the
''' administrator types the password again). Stored text: "dpapi:v1:" + base64. The plain text is never logged.
''' </summary>
Public NotInheritable Class SecretProtector

    Private Sub New()
    End Sub

    Public Const Prefix As String = "dpapi:v1:"
    Private Shared ReadOnly Entropy As Byte() = Encoding.UTF8.GetBytes("LenSync.studio_settings.smtp")

    Public Shared Function Protect(plain As String) As String
        If String.IsNullOrEmpty(plain) Then Return Nothing
        Dim bytes As Byte() = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.LocalMachine)
        Return Prefix & Convert.ToBase64String(bytes)
    End Function

    ''' <summary>The plain text, or Nothing when the value is empty, not ours, or was encrypted on another PC.</summary>
    Public Shared Function Unprotect(stored As String) As String
        If String.IsNullOrEmpty(stored) OrElse Not stored.StartsWith(Prefix, StringComparison.Ordinal) Then Return Nothing
        Try
            Dim bytes As Byte() = ProtectedData.Unprotect(Convert.FromBase64String(stored.Substring(Prefix.Length)), Entropy, DataProtectionScope.LocalMachine)
            Return Encoding.UTF8.GetString(bytes)
        Catch ex As Exception When TypeOf ex Is CryptographicException OrElse TypeOf ex Is FormatException
            AppLog.Warn("The stored SMTP password could not be decrypted on this PC (it was saved on another PC?). Enter it again in Settings > Email.")
            Return Nothing
        End Try
    End Function

End Class
