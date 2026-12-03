Namespace My

    ' Startup: Raised when the application starts, before the startup form is created.
    ' Shutdown: Raised after all application forms are closed.
    ' UnhandledException: Raised if the application encounters an unhandled exception.
    Partial Friend Class MyApplication

        ''' <summary>
        ''' Last-resort handler: show a friendly message instead of crashing the app.
        ''' </summary>
        Private Sub MyApplication_UnhandledException(sender As Object, e As Microsoft.VisualBasic.ApplicationServices.UnhandledExceptionEventArgs) Handles Me.UnhandledException
            e.ExitApplication = False
            Try
                frmMessage.ShowError(Nothing, "Something went wrong",
                    "LenSync hit an unexpected problem and stopped that action. Your saved data is not affected." &
                    Environment.NewLine & Environment.NewLine & "Details: " & e.Exception.Message)
            Catch
                MessageBox.Show(e.Exception.Message, AppInfo.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End Sub

    End Class

End Namespace
