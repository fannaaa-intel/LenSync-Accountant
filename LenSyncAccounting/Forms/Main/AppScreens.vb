''' <summary>Every screen the main window can show.</summary>
Public Enum AppScreen
    Dashboard
    Income
    Expenses
    JournalEntries
    Reports
    Users
    Settings
    MyAccount
End Enum

''' <summary>
''' Screen names and the role rules from CLAUDE.md (Roles table). The sidebar hides admin-only screens
''' for Staff, AND frmMain / each screen checks CanOpen again when it opens.
''' </summary>
Public NotInheritable Class AppScreens

    Private Sub New()
    End Sub

    Public Shared Function IsAdminOnly(screen As AppScreen) As Boolean
        Select Case screen
            Case AppScreen.JournalEntries, AppScreen.Reports, AppScreen.Users, AppScreen.Settings
                Return True
        End Select
        Return False
    End Function

    ''' <summary>True when the logged-in user may open the screen (checked live against Session).</summary>
    Public Shared Function CanOpen(screen As AppScreen) As Boolean
        If Not Session.IsLoggedIn Then Return False
        Return Not IsAdminOnly(screen) OrElse Session.IsAdmin
    End Function

    Public Shared Function Title(screen As AppScreen) As String
        Select Case screen
            Case AppScreen.Dashboard : Return "Dashboard"
            Case AppScreen.Income : Return "Income Monitoring"
            Case AppScreen.Expenses : Return "Expense Monitoring"
            Case AppScreen.JournalEntries : Return "Journal Entries"
            Case AppScreen.Reports : Return "Financial Reports"
            Case AppScreen.Users : Return "User Management"
            Case AppScreen.Settings : Return "Settings"
            Case Else : Return "My Account"
        End Select
    End Function

    ''' <summary>Build phase (docs/PHASES.md) that delivers the screen; 0 = already built.</summary>
    Public Shared Function Phase(screen As AppScreen) As Integer
        Select Case screen
            Case AppScreen.Dashboard : Return 0
            Case AppScreen.Income : Return 4
            Case AppScreen.Expenses, AppScreen.JournalEntries : Return 5
            Case AppScreen.Reports : Return 7
            Case AppScreen.Users, AppScreen.MyAccount : Return 8
            Case Else : Return 9
        End Select
    End Function

    Public Shared Function Description(screen As AppScreen) As String
        Select Case screen
            Case AppScreen.Income
                Return "Payments imported from the Billing System: refresh, verify, flag duplicates, and totals by service, package and payment method."
            Case AppScreen.Expenses
                Return "Purchases from the Inventory System and operating expenses: add, verify, adjust (through journal entries) and search."
            Case AppScreen.JournalEntries
                Return "Adjustments and corrections: review Draft entries, post them, and reverse posted ones."
            Case AppScreen.Reports
                Return "Income Statement for any period, built only from verified transactions and posted journal entries."
            Case AppScreen.Users
                Return "Approve sign-ups, add and edit users, unlock accounts, reset passwords and view activity."
            Case AppScreen.Settings
                Return "Studio details and logo, accounting method, categories, email, backup and restore."
            Case AppScreen.MyAccount
                Return "Update your own profile and change your password."
            Case Else
                Return ""
        End Select
    End Function

End Class
