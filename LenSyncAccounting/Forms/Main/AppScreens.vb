''' <summary>Every screen the main window can show.</summary>
Public Enum AppScreen
    Dashboard
    Income
    Expenses
    JournalEntries
    FixedAssets
    Reports
    Users
    Settings
    MyAccount
End Enum

''' <summary>
''' Why a screen was opened (the context of frmMain.Navigate). The dashboard sends these and the screens
''' compare with the same constants, so wording changes can't break the wiring. They are also shown to
''' the user by ucPlaceholder ("You opened it from: ...").
''' </summary>
Public NotInheritable Class NavContexts

    Private Sub New()
    End Sub

    Public Const RevenueTile As String = "Total Revenue tile"
    Public Const ReceivablesTile As String = "Receivables tile"
    Public Const BalancesDue As String = "Needs attention: receivables due"
    Public Const ImportsToVerify As String = "Needs attention: waiting for approval"
    Public Const LikelyDuplicates As String = "Needs attention: likely duplicates"
    Public Const RefreshFromBilling As String = "Quick action: Refresh from Billing"
    Public Const ExpensesTile As String = "Total Expenses tile"
    Public Const PayablesTile As String = "Payables tile"
    Public Const UnpaidSupplierBills As String = "Needs attention: payables due"
    Public Const AddOperatingExpense As String = "Quick action: Add operating expense"
    Public Const RefreshFromInventory As String = "Quick action: Refresh from Inventory"
    Public Const JournalsToPost As String = "Needs attention: journal entries to post"
    Public Const PaymentsToVerify As String = "Needs attention: payments waiting for approval"
    Public Const MyRejectedExpenses As String = "Needs attention: my rejected expenses"
    Public Const MyRejectedPayments As String = "Needs attention: my rejected payments"
    Public Const DepreciationDue As String = "Needs attention: depreciation not posted"
    Public Const GenerateReport As String = "Quick action: Generate report"

    Private Const PeriodSeparator As String = " · "

    ''' <summary>"Total Revenue tile · Month": the context plus the dashboard period it was clicked in.</summary>
    Public Shared Function WithPeriod(context As String, period As DashboardPeriod) As String
        Return context & PeriodSeparator & period.ToString()
    End Function

    ''' <summary>True when context is base, with or without a period suffix.</summary>
    Public Shared Function [Is](context As String, base As String) As Boolean
        If String.IsNullOrEmpty(context) Then Return False
        Return context = base OrElse context.StartsWith(base & PeriodSeparator, StringComparison.Ordinal)
    End Function

    ''' <summary>The period suffix added by WithPeriod, if any.</summary>
    Public Shared Function PeriodOf(context As String) As DashboardPeriod?
        If String.IsNullOrEmpty(context) Then Return Nothing
        Dim i As Integer = context.LastIndexOf(PeriodSeparator, StringComparison.Ordinal)
        If i < 0 Then Return Nothing
        Dim p As DashboardPeriod
        If [Enum].TryParse(context.Substring(i + PeriodSeparator.Length), p) Then Return p
        Return Nothing
    End Function

End Class

''' <summary>
''' Screen names and the role rules from CLAUDE.md (Roles table). The sidebar hides admin-only screens
''' for Staff, AND frmMain / each screen checks CanOpen again when it opens.
''' </summary>
Public NotInheritable Class AppScreens

    Private Sub New()
    End Sub

    Public Shared Function IsAdminOnly(screen As AppScreen) As Boolean
        Select Case screen
            Case AppScreen.JournalEntries, AppScreen.FixedAssets, AppScreen.Reports, AppScreen.Users, AppScreen.Settings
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
            Case AppScreen.Income : Return "Receivables"
            Case AppScreen.Expenses : Return "Payables"
            Case AppScreen.JournalEntries : Return "Journal Entries"
            Case AppScreen.FixedAssets : Return "Fixed Assets"
            Case AppScreen.Reports : Return "Financial Reports"
            Case AppScreen.Users : Return "User Management"
            Case AppScreen.Settings : Return "Settings"
            Case Else : Return "My Account"
        End Select
    End Function

    ''' <summary>Build phase (docs/PHASES.md) that delivers the screen; 0 = already built.</summary>
    Public Shared Function Phase(screen As AppScreen) As Integer
        Select Case screen
            Case AppScreen.Dashboard, AppScreen.Income, AppScreen.Expenses, AppScreen.JournalEntries, AppScreen.FixedAssets, AppScreen.Reports,
                 AppScreen.Users, AppScreen.Settings, AppScreen.MyAccount : Return 0
            Case Else : Return 0
        End Select
    End Function

    Public Shared Function Description(screen As AppScreen) As String
        Select Case screen
            Case AppScreen.Income
                Return "What customers still owe, by due date, and every payment imported from the Billing System: approve, flag duplicates, and totals by service, package and payment method."
            Case AppScreen.Expenses
                Return "What the studio still owes, by due date, and every purchase and operating expense: add, approve, record payments, adjust (through journal entries) and search."
            Case AppScreen.JournalEntries
                Return "Adjustments and corrections: review Draft entries, post them, and reverse posted ones."
            Case AppScreen.FixedAssets
                Return "Equipment capitalised from expenses: register, monthly straight-line depreciation and disposal."
            Case AppScreen.Reports
                Return "Income Statement for any period, built only from approved transactions and posted journal entries."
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

''' <summary>
''' A screen that shows the studio name in its header caption. frmMain loads the studio settings after the window
''' is shown, so a screen opened before that gets "" and is given the name here when it arrives.
''' </summary>
Public Interface IStudioNameScreen
    Sub SetStudioName(studioName As String)
End Interface
