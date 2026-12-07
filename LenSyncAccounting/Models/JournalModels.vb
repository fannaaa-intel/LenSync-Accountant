''' <summary>Status filter of the Journal Entries screen.</summary>
Public Enum JournalStatusFilter
    All
    Draft
    Posted
    Void
End Enum

''' <summary>Filters of the Journal Entries screen. Dates: [FromDate, ToExclusive) on the entry date.</summary>
Public Class JournalFilter
    Public Property FromDate As Date
    Public Property ToExclusive As Date
    Public Property Status As JournalStatusFilter = JournalStatusFilter.All
    Public Property Search As String = ""
End Class

''' <summary>Fixed journal values (schema CHECK constraints).</summary>
Public NotInheritable Class JournalRules
    Private Sub New()
    End Sub

    Public Const StatusDraft As String = "Draft"
    Public Const StatusPosted As String = "Posted"
    Public Const StatusVoid As String = "Void"
    Public Const TextReversed As String = "Reversed"

    Public Const TypeAdjustment As String = "Adjustment"
    Public Const TypeReversal As String = "Reversal"
End Class

''' <summary>One journal entry in the list.</summary>
Public Class JournalEntryRow
    Public Property Id As Integer
    Public Property EntryNo As String = ""
    Public Property EntryDate As Date
    Public Property Reference As String = ""
    Public Property Description As String = ""
    Public Property EntryType As String = ""
    Public Property Status As String = ""
    Public Property TotalDebit As Decimal
    Public Property TotalCredit As Decimal
    Public Property LineCount As Integer
    Public Property CreatedBy As String = ""
    Public Property CreatedAt As DateTime
    Public Property PostedBy As String = ""
    Public Property PostedAt As DateTime?
    Public Property VoidReason As String = ""
    ''' <summary>The entry this one reverses (Reversal entries).</summary>
    Public Property ReversesEntryNo As String = ""
    ''' <summary>The reversal that cancels this entry ("" when not reversed).</summary>
    Public Property ReversedByNo As String = ""
    Public Property RelatedExpenseId As Integer?
    Public Property RelatedExpenseNo As String = ""
    Public Property ClosedPeriodName As String = ""

    Public ReadOnly Property IsBalanced As Boolean
        Get
            Return LineCount >= 2 AndAlso TotalDebit > 0D AndAlso TotalDebit = TotalCredit
        End Get
    End Property

    ''' <summary>Draft / Posted / Reversed / Void (the badge).</summary>
    Public ReadOnly Property StateText As String
        Get
            If Status = JournalRules.StatusPosted AndAlso ReversedByNo.Length > 0 Then Return JournalRules.TextReversed
            Return Status
        End Get
    End Property

    Public ReadOnly Property CanPost As Boolean
        Get
            Return Status = JournalRules.StatusDraft AndAlso IsBalanced
        End Get
    End Property

    ''' <summary>Posted, not reversed yet, and not itself a reversal (reverse the original instead).</summary>
    Public ReadOnly Property CanReverse As Boolean
        Get
            Return Status = JournalRules.StatusPosted AndAlso ReversedByNo.Length = 0 AndAlso EntryType <> JournalRules.TypeReversal
        End Get
    End Property

    Public ReadOnly Property CanVoid As Boolean
        Get
            Return Status = JournalRules.StatusDraft
        End Get
    End Property
End Class

''' <summary>One debit or credit line.</summary>
Public Class JournalLine
    Public Property LineNo As Integer
    Public Property AccountId As Integer
    Public Property AccountCode As String = ""
    Public Property AccountName As String = ""
    Public Property AccountType As String = ""
    Public Property Description As String = ""
    Public Property Debit As Decimal
    Public Property Credit As Decimal

    Public ReadOnly Property AccountText As String
        Get
            Return AccountCode & "  " & AccountName
        End Get
    End Property
End Class

''' <summary>A line to write (adjustments, reversals).</summary>
Public Class JournalLineInput
    Public Property AccountId As Integer
    ''' <summary>Filled for previews ("6050  Transportation").</summary>
    Public Property AccountText As String = ""
    Public Property Description As String = ""
    Public Property Debit As Decimal
    Public Property Credit As Decimal
End Class

''' <summary>A ledger (chart of accounts) entry.</summary>
Public Class LedgerAccount
    Public Property Id As Integer
    Public Property Code As String = ""
    Public Property Name As String = ""
    ''' <summary>Asset / Liability / Equity / Revenue / Cost of Services / Operating Expense.</summary>
    Public Property AccountType As String = ""

    Public ReadOnly Property DisplayName As String
        Get
            Return Code & "  " & Name
        End Get
    End Property

    Public Overrides Function ToString() As String
        Return DisplayName
    End Function
End Class

''' <summary>A journal action the rules don't allow. Message is written for users.</summary>
Public Class JournalActionException
    Inherits ActionRefusedException

    Public Sub New(message As String)
        MyBase.New(message)
    End Sub
End Class
