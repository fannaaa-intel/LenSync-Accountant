Imports System.Reflection

''' <summary>
''' The product's own name and version (LenSync). The STUDIO's name, logo and address are
''' separate and come from the studio_settings table, never from here.
''' </summary>
Public NotInheritable Class AppInfo

    Private Sub New()
    End Sub

    Public Const ProductName As String = "LenSync"
    Public Const ProductSubtitle As String = "Accounting Management System"
    Public Const ProductTitle As String = ProductName & " — " & ProductSubtitle

    Public Shared ReadOnly Property Version As String
        Get
            Dim v As Version = Assembly.GetExecutingAssembly().GetName().Version
            Return $"{v.Major}.{v.Minor}.{v.Build}"
        End Get
    End Property

End Class
