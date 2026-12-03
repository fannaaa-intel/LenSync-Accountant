''' <summary>Outcome of a log-in attempt.</summary>
Public Enum LoginStatus
    Success
    InvalidCredentials
    ''' <summary>The account is locked (already, or by this attempt).</summary>
    Locked
    Pending
    Inactive
    Suspended
End Enum

Public Class LoginResult
    Public Property Status As LoginStatus
    Public Property User As User
    ''' <summary>Wrong passwords left before the account locks (InvalidCredentials only).</summary>
    Public Property AttemptsLeft As Integer
    ''' <summary>Text for the login screen.</summary>
    Public Property Message As String = ""
End Class

''' <summary>Result of a service call that either works or returns a message for the user.</summary>
Public Class ActionResult
    Public Property Ok As Boolean
    Public Property Message As String = ""

    Public Shared Function Success(Optional message As String = "") As ActionResult
        Return New ActionResult With {.Ok = True, .Message = message}
    End Function

    Public Shared Function Fail(message As String) As ActionResult
        Return New ActionResult With {.Ok = False, .Message = message}
    End Function
End Class

''' <summary>Forgot password, step 1: the account that was found.</summary>
Public Class ResetAccountResult
    Inherits ActionResult
    Public Property UserId As Integer
    Public Property Username As String = ""
    Public Property MaskedEmail As String = ""
End Class

''' <summary>Forgot password: result of sending (or re-sending) the 6-digit code.</summary>
Public Class SendCodeResult
    Inherits ActionResult
    ''' <summary>Expiry by the database clock (what the check uses).</summary>
    Public Property ExpiresAt As DateTime
    ''' <summary>Lifetime of the code, for the countdown on screen (independent of the PC clock).</summary>
    Public Property ExpiresInSeconds As Integer
    ''' <summary>True when email isn't configured and the code is shown on screen instead (DEV MODE).</summary>
    Public Property DevMode As Boolean
    ''' <summary>The plain code, ONLY in dev mode (so the screen can show it). Empty otherwise.</summary>
    Public Property DevCode As String = ""
    ''' <summary>Seconds to wait before another code can be requested (when refused for being too soon).</summary>
    Public Property RetryAfterSeconds As Integer
End Class

''' <summary>Forgot password, step 2: the verified reset request.</summary>
Public Class VerifyCodeResult
    Inherits ActionResult
    Public Property ResetId As Integer
End Class
