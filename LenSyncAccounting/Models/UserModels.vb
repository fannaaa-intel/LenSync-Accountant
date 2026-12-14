Imports System.Security.Cryptography

''' <summary>A refused User Management / My Account action (administrators only, last administrator, own account...).</summary>
Public Class UserActionException
    Inherits ActionRefusedException

    Public Sub New(message As String)
        MyBase.New(message)
    End Sub

End Class

''' <summary>Fixed names and small rules shared by User Management, My Account and the tests.</summary>
Public NotInheritable Class UserRules

    Private Sub New()
    End Sub

    ''' <summary>audit_log.table_name of every user change (adds, edits, status changes, resets, ended sessions).</summary>
    Public Const Table As String = "users"
    Public Const MaxFullName As Integer = 120
    Public Const MaxEmail As Integer = 150
    Public Const MaxContact As Integer = 20

    ''' <summary>Status filter of the Users list: the four account statuses plus Locked and Deleted.</summary>
    Public Const FilterLocked As String = "Locked"
    Public Const FilterDeleted As String = "Deleted"

    Public Shared ReadOnly Roles As String() = {UserRoles.Administrator, UserRoles.Staff}
    Public Shared ReadOnly Statuses As String() = {UserStatuses.Active, UserStatuses.Pending, UserStatuses.Inactive, UserStatuses.Suspended}

    ''' <summary>Contact numbers: digits, spaces, +, -, parentheses (e.g. 0917 123 4567, +63 917 123 4567).</summary>
    Public Shared Function IsValidContact(text As String) As Boolean
        If String.IsNullOrWhiteSpace(text) Then Return True
        Dim t As String = text.Trim()
        Return t.Length <= MaxContact AndAlso t.All(Function(c) Char.IsDigit(c) OrElse "+-() ".IndexOf(c) >= 0) AndAlso t.Count(AddressOf Char.IsDigit) >= 7
    End Function

    ''' <summary>
    ''' A random temporary password that meets the studio's password rules: 12+ characters with upper and lower case
    ''' letters, digits and a symbol, without look-alike characters (0/O, 1/l/I). Cryptographic random generator.
    ''' </summary>
    Public Shared Function NewTemporaryPassword(policy As PasswordPolicy, Optional username As String = Nothing) As String
        Const upper As String = "ABCDEFGHJKLMNPQRSTUVWXYZ"
        Const lower As String = "abcdefghijkmnopqrstuvwxyz"
        Const digits As String = "23456789"
        Const symbols As String = "!@#$%&*?"
        Dim all As String = upper & lower & digits & symbols
        Dim length As Integer = Math.Max(12, If(policy Is Nothing, 12, policy.MinLength))
        Using rng = RandomNumberGenerator.Create()
            Dim pick As Func(Of String, Char) =
                Function(set_)
                    Dim b(3) As Byte
                    rng.GetBytes(b)
                    Return set_(CInt(BitConverter.ToUInt32(b, 0) Mod CUInt(set_.Length)))
                End Function
            For attempt As Integer = 1 To 50
                Dim chars As New List(Of Char) From {pick(upper), pick(lower), pick(digits), pick(symbols)}
                While chars.Count < length
                    chars.Add(pick(all))
                End While
                ' Shuffle (Fisher-Yates) so the required kinds are not always first.
                For i As Integer = chars.Count - 1 To 1 Step -1
                    Dim b(3) As Byte
                    rng.GetBytes(b)
                    Dim j As Integer = CInt(BitConverter.ToUInt32(b, 0) Mod CUInt(i + 1))
                    Dim tmp As Char = chars(i)
                    chars(i) = chars(j)
                    chars(j) = tmp
                Next
                Dim pw As New String(chars.ToArray())
                If policy Is Nothing OrElse policy.Problem(pw, username) Is Nothing Then Return pw
            Next
        End Using
        Throw New InvalidOperationException("Could not make a temporary password that meets the password rules.")
    End Function

    ''' <summary>
    ''' The old → new pairs of an audit row, field by field (both sides are the flat JSON AuditService writes).
    ''' Fields only on one side show "—" on the other.
    ''' </summary>
    Public Shared Function ValueChanges(oldJson As String, newJson As String) As List(Of AuditValueChange)
        Dim oldV As List(Of KeyValuePair(Of String, String)) = AuditService.ParseFlatJson(oldJson)
        Dim newV As List(Of KeyValuePair(Of String, String)) = AuditService.ParseFlatJson(newJson)
        Dim list As New List(Of AuditValueChange)
        Dim keys As New List(Of String)
        For Each kv In oldV.Concat(newV)
            If Not keys.Contains(kv.Key) Then keys.Add(kv.Key)
        Next
        For Each k In keys
            Dim o = oldV.Where(Function(p) p.Key = k).Select(Function(p) p.Value).DefaultIfEmpty(Nothing).First()
            Dim n = newV.Where(Function(p) p.Key = k).Select(Function(p) p.Value).DefaultIfEmpty(Nothing).First()
            list.Add(New AuditValueChange With {.Field = k, .OldValue = If(o, "—"), .NewValue = If(n, "—"),
                                                .Changed = Not String.Equals(o, n, StringComparison.Ordinal)})
        Next
        Return list
    End Function

End Class

''' <summary>One field of an audit row: before and after.</summary>
Public Class AuditValueChange
    Public Property Field As String = ""
    Public Property OldValue As String = ""
    Public Property NewValue As String = ""
    Public Property Changed As Boolean
End Class

''' <summary>A users row as User Management shows it (never the password hash).</summary>
Public Class UserRow
    Public Property Id As Integer
    Public Property FullName As String = ""
    Public Property Username As String = ""
    Public Property Email As String = ""
    Public Property ContactNo As String = ""
    Public Property Role As String = UserRoles.Staff
    Public Property Status As String = UserStatuses.Pending
    Public Property IsLocked As Boolean
    Public Property LockedAt As DateTime?
    Public Property FailedLoginAttempts As Integer
    Public Property LastLoginAt As DateTime?
    Public Property MustChangePassword As Boolean
    Public Property PasswordChangedAt As DateTime?
    Public Property CreatedAt As DateTime
    Public Property CreatedByName As String = ""
    Public Property ApprovedAt As DateTime?
    Public Property ApprovedByName As String = ""
    Public Property IsDeleted As Boolean
    Public Property DeletedAt As DateTime?
    Public Property DeletedByName As String = ""
    Public Property ActiveSessions As Integer

    Public ReadOnly Property IsAdmin As Boolean
        Get
            Return Role = UserRoles.Administrator
        End Get
    End Property

    ''' <summary>"USR-0002": the User ID the list shows (users.id, zero-padded).</summary>
    Public ReadOnly Property UserCode As String
        Get
            Return "USR-" & Id.ToString("0000")
        End Get
    End Property

    ''' <summary>What the Status column shows: Deleted, else the account status.</summary>
    Public ReadOnly Property StatusText As String
        Get
            Return If(IsDeleted, UserRules.FilterDeleted, Status)
        End Get
    End Property

    ''' <summary>"Locked (5 failed)", "2 failed" or "".</summary>
    Public ReadOnly Property SecurityText As String
        Get
            If IsLocked Then Return $"Locked ({FailedLoginAttempts} failed)"
            If FailedLoginAttempts > 0 Then Return Formatters.Count(FailedLoginAttempts, "failed try", "failed tries")
            Return ""
        End Get
    End Property

    ''' <summary>True when the row passes the Users list's status filter (All = every account not deleted).</summary>
    Public Function MatchesStatus(filter As String) As Boolean
        If String.IsNullOrEmpty(filter) OrElse filter.StartsWith("All", StringComparison.Ordinal) Then Return Not IsDeleted
        If filter = UserRules.FilterDeleted Then Return IsDeleted
        If IsDeleted Then Return False
        If filter = UserRules.FilterLocked Then Return IsLocked
        Return Status = filter
    End Function
End Class

''' <summary>What Add / Edit user saves.</summary>
Public Class UserInput
    Public Property FullName As String = ""
    Public Property Username As String = ""
    Public Property Email As String = ""
    Public Property ContactNo As String = ""
    Public Property Role As String = UserRoles.Staff
    Public Property Status As String = UserStatuses.Active
End Class

''' <summary>The Users tab: every account (deleted ones too, for the Deleted filter) and the counts.</summary>
Public Class UserPageData
    Public Property Users As New List(Of UserRow)
    Public Property ActiveSessions As New List(Of SessionRow)

    Public ReadOnly Property Total As Integer
        Get
            Return Users.Where(Function(u) Not u.IsDeleted).Count()
        End Get
    End Property

    Public Function CountStatus(status As String) As Integer
        Return Users.Where(Function(u) Not u.IsDeleted AndAlso u.Status = status).Count()
    End Function

    Public ReadOnly Property Locked As Integer
        Get
            Return Users.Where(Function(u) Not u.IsDeleted AndAlso u.IsLocked).Count()
        End Get
    End Property
End Class

''' <summary>A user_sessions row (Login &amp; security).</summary>
Public Class SessionRow
    Public Property Id As Integer
    Public Property UserId As Integer
    Public Property Username As String = ""
    Public Property FullName As String = ""
    Public Property Role As String = ""
    Public Property MachineName As String = ""
    Public Property StartedAt As DateTime
    Public Property LastActivityAt As DateTime
    Public Property EndedAt As DateTime?
    Public Property EndReason As String = ""

    ''' <summary>The session of whoever is logged in on this PC.</summary>
    Public ReadOnly Property IsCurrent As Boolean
        Get
            Return Session.SessionId <> 0 AndAlso Id = Session.SessionId
        End Get
    End Property
End Class

''' <summary>A login_history row.</summary>
Public Class LoginEventRow
    Public Property Id As Long
    Public Property OccurredAt As DateTime
    Public Property UserId As Integer?
    Public Property Username As String = ""
    Public Property EventType As String = ""
    Public Property MachineName As String = ""
    Public Property Details As String = ""
End Class

''' <summary>A password_resets row (emailed codes), for "Track password reset requests". Never the code.</summary>
Public Class PasswordResetInfo
    Public Property Id As Integer
    Public Property Username As String = ""
    Public Property SentTo As String = ""
    Public Property RequestedAt As DateTime
    Public Property ExpiresAt As DateTime
    Public Property VerifiedAt As DateTime?
    Public Property UsedAt As DateTime?
    Public Property Attempts As Integer
    Public Property DbNow As DateTime

    Public ReadOnly Property State As String
        Get
            If UsedAt.HasValue Then Return "Password changed"
            If DbNow > ExpiresAt Then Return If(VerifiedAt.HasValue, "Verified, not finished", "Expired")
            If Attempts >= AuthService.MaxCodeAttempts Then Return "Too many wrong codes"
            Return If(VerifiedAt.HasValue, "Verified", "Waiting for code")
        End Get
    End Property
End Class

''' <summary>Login history search (Login &amp; security tab).</summary>
Public Class LoginHistoryFilter
    Public Property Search As String = ""
    Public Property EventType As String = ""
    Public Property FromDate As Date = Date.Today.AddDays(-30)
    Public Property ToExclusive As Date = Date.Today.AddDays(1)
    Public Property Limit As Integer = 2000
End Class

''' <summary>Activity log search: user, action and date range, plus free text over the description / table.</summary>
Public Class AuditFilter
    Public Property Username As String = ""
    Public Property Action As String = ""
    ''' <summary>All, Add, Edit, Delete or Other (AuditGroups).</summary>
    Public Property Group As String = AuditGroups.All
    Public Property FromDate As Date = Date.Today.AddDays(-30)
    Public Property ToExclusive As Date = Date.Today.AddDays(1)
    Public Property Search As String = ""
    Public Property Limit As Integer = 2000
End Class

''' <summary>
''' The activity log's type filter: audit_log actions grouped into Add / Edit / Delete, and everything else (also
''' actions added later) in Other, so no row is ever in no group. Void counts as Delete: it is how a journal entry or
''' a bill payment is taken out of the books.
''' </summary>
Public NotInheritable Class AuditGroups
    Private Sub New()
    End Sub

    Public Const All As String = "All"
    Public Const Add As String = "Add"
    Public Const Edit As String = "Edit"
    Public Const Delete As String = "Delete"
    Public Const Other As String = "Other"
    Public Shared ReadOnly Names As String() = {All, Add, Edit, Delete, Other}

    Private Shared ReadOnly Map As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
        {AuditService.Actions.Add, Add}, {AuditService.Actions.Import, Add}, {AuditService.Actions.SignUp, Add},
        {AuditService.Actions.RecordPayment, Add},
        {AuditService.Actions.Edit, Edit}, {AuditService.Actions.Adjust, Edit}, {AuditService.Actions.ChangePassword, Edit},
        {AuditService.Actions.ResetPassword, Edit},
        {AuditService.Actions.Delete, Delete}, {AuditService.Actions.DeleteBackup, Delete}, {AuditService.Actions.Void, Delete}}

    ''' <summary>The group of an audit_log action.</summary>
    Public Shared Function GroupOf(action As String) As String
        Dim g As String = Nothing
        Return If(action IsNot Nothing AndAlso Map.TryGetValue(action, g), g, Other)
    End Function

    Public Shared Function Matches(group As String, action As String) As Boolean
        Return String.IsNullOrEmpty(group) OrElse group = All OrElse GroupOf(action) = group
    End Function

    ''' <summary>The actions listed for Add, Edit or Delete; for Other, every listed one (Other = none of these).</summary>
    Public Shared Function ActionsFor(group As String) As List(Of String)
        Return Map.Where(Function(kv) group = Other OrElse kv.Value = group).Select(Function(kv) kv.Key).ToList()
    End Function
End Class

''' <summary>An audit_log row for the Activity log viewer.</summary>
Public Class AuditLogRow
    Public Property Id As Long
    Public Property CreatedAt As DateTime
    Public Property UserId As Integer?
    Public Property Username As String = ""
    Public Property Action As String = ""
    Public Property TableName As String = ""
    Public Property RecordId As Long?
    Public Property Description As String = ""
    Public Property OldValues As String = ""
    Public Property NewValues As String = ""
    Public Property MachineName As String = ""
End Class

''' <summary>Activity log search result: the rows (newest first) and whether the limit cut it short.</summary>
Public Class AuditSearchResult
    Public Property Rows As New List(Of AuditLogRow)
    Public Property Truncated As Boolean
End Class

''' <summary>How the session watcher (frmMain) finds the current session in the database.</summary>
Public Class SessionState
    Public Property Exists As Boolean
    Public Property Ended As Boolean
    Public Property EndReason As String = ""
    Public Property UserStatus As String = ""
    Public Property UserRole As String = ""
    Public Property UserDeleted As Boolean

    ''' <summary>True when this PC must log out: the session was ended, or the account was changed so it may not stay in.</summary>
    Public Function MustLogOut(currentRole As String) As Boolean
        If Not Exists Then Return False
        Return Ended OrElse UserDeleted OrElse UserStatus <> UserStatuses.Active OrElse
               Not String.Equals(UserRole, currentRole, StringComparison.Ordinal)
    End Function
End Class
