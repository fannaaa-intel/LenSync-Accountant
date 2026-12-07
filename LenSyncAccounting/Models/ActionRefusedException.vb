''' <summary>
''' An action the accounting rules don't allow: closed period, wrong state, administrators only, bad input.
''' The message is written for the user and is shown as-is (warning box). Every screen's "refused" path
''' catches this one type; RevenueActionException, ExpenseActionException and JournalActionException
''' derive from it.
''' </summary>
Public Class ActionRefusedException
    Inherits Exception

    Public Sub New(message As String)
        MyBase.New(message)
    End Sub

End Class
