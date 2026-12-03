Imports System.IO

''' <summary>
''' Plain text log for problems and developer notes:
''' %LOCALAPPDATA%\LenSync\Accounting\logs\lensync-yyyyMMdd.log. Never throws.
''' Never write passwords here. The only secret that may appear is a DEV MODE reset code, and only
''' while email is not configured (see EmailService).
''' </summary>
Public NotInheritable Class AppLog

    Private Sub New()
    End Sub

    Private Shared ReadOnly _lock As New Object()

    Public Shared ReadOnly Property Folder As String
        Get
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                "LenSync", "Accounting", "logs")
        End Get
    End Property

    Public Shared ReadOnly Property CurrentFile As String
        Get
            Return Path.Combine(Folder, $"lensync-{DateTime.Now:yyyyMMdd}.log")
        End Get
    End Property

    Public Shared Sub Info(message As String)
        Write("INFO ", message)
    End Sub

    Public Shared Sub Warn(message As String)
        Write("WARN ", message)
    End Sub

    Public Shared Sub [Error](message As String, Optional ex As Exception = Nothing)
        Write("ERROR", If(ex Is Nothing, message, message & Environment.NewLine & ex.ToString()))
    End Sub

    Private Shared Sub Write(level As String, message As String)
        Dim line As String = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}"
        Debug.WriteLine(line)
        Try
            SyncLock _lock
                Directory.CreateDirectory(Folder)
                File.AppendAllText(CurrentFile, line & Environment.NewLine)
            End SyncLock
        Catch
            ' Logging must never break the app.
        End Try
    End Sub

End Class
