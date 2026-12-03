''' <summary>
''' Who is logged in on this PC right now. Filled by AuthService.Login, cleared by AuthService.Logout.
''' Screens check Session.IsAdmin when they open (role rules in CLAUDE.md), not only by hiding buttons.
''' </summary>
Public NotInheritable Class Session

    Private Sub New()
    End Sub

    Private Shared _user As User
    Private Shared _sessionId As Integer
    Private Shared _startedAt As DateTime

    Public Shared ReadOnly Property CurrentUser As User
        Get
            Return _user
        End Get
    End Property

    ''' <summary>user_sessions.id of the current session (0 when nobody is logged in).</summary>
    Public Shared ReadOnly Property SessionId As Integer
        Get
            Return _sessionId
        End Get
    End Property

    Public Shared ReadOnly Property StartedAt As DateTime
        Get
            Return _startedAt
        End Get
    End Property

    Public Shared ReadOnly Property IsLoggedIn As Boolean
        Get
            Return _user IsNot Nothing
        End Get
    End Property

    Public Shared ReadOnly Property IsAdmin As Boolean
        Get
            Return _user IsNot Nothing AndAlso _user.IsAdmin
        End Get
    End Property

    Friend Shared Sub Start(user As User, sessionId As Integer)
        _user = user
        _sessionId = sessionId
        _startedAt = DateTime.Now
    End Sub

    Friend Shared Sub Clear()
        _user = Nothing
        _sessionId = 0
        _startedAt = Nothing
    End Sub

End Class
