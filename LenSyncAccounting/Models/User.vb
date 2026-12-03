''' <summary>Fixed role names (match the CHECK constraint on users.role).</summary>
Public NotInheritable Class UserRoles
    Private Sub New()
    End Sub
    Public Const Administrator As String = "Administrator"
    Public Const Staff As String = "Staff"
End Class

''' <summary>Account status names (match the CHECK constraint on users.status).</summary>
Public NotInheritable Class UserStatuses
    Private Sub New()
    End Sub
    Public Const Active As String = "Active"
    Public Const Inactive As String = "Inactive"
    Public Const Pending As String = "Pending"
    Public Const Suspended As String = "Suspended"
End Class

''' <summary>A row of the users table. The password hash stays inside the Data / Services layers.</summary>
Public Class User
    Public Property Id As Integer
    Public Property FullName As String = ""
    Public Property Username As String = ""
    Public Property Email As String = ""
    Public Property ContactNo As String
    Public Property Role As String = UserRoles.Staff
    Public Property Status As String = UserStatuses.Pending
    Public Property IsLocked As Boolean
    Public Property FailedLoginAttempts As Integer
    Public Property LastLoginAt As DateTime?
    Public Property MustChangePassword As Boolean
    Friend Property PasswordHash As String = ""

    Public ReadOnly Property IsAdmin As Boolean
        Get
            Return String.Equals(Role, UserRoles.Administrator, StringComparison.OrdinalIgnoreCase)
        End Get
    End Property

    ''' <summary>First word of the full name, for greetings.</summary>
    Public ReadOnly Property FirstName As String
        Get
            Dim name As String = If(FullName, "").Trim()
            If name.Length = 0 Then Return Username
            Dim space As Integer = name.IndexOf(" "c)
            Return If(space > 0, name.Substring(0, space), name)
        End Get
    End Property
End Class
