Imports System.Text.RegularExpressions

''' <summary>Strength shown by the password meter.</summary>
Public Enum PasswordStrength
    None
    Weak
    Moderate
    Strong
End Enum

''' <summary>
''' Password rules from Settings &gt; User &amp; Access (studio_settings). Used both by the live meter on
''' the screens and by AuthService before any password is saved.
''' </summary>
Public Class PasswordPolicy

    ''' <summary>BCrypt only reads the first 72 bytes; stay well under that.</summary>
    Public Const MaxLength As Integer = 64

    Public ReadOnly Property MinLength As Integer
    Public ReadOnly Property RequireUppercase As Boolean
    Public ReadOnly Property RequireNumber As Boolean
    Public ReadOnly Property RequireSymbol As Boolean

    Public Sub New(minLength As Integer, requireUppercase As Boolean, requireNumber As Boolean, requireSymbol As Boolean)
        Me.MinLength = Math.Max(6, Math.Min(MaxLength, minLength))
        Me.RequireUppercase = requireUppercase
        Me.RequireNumber = requireNumber
        Me.RequireSymbol = requireSymbol
    End Sub

    ''' <summary>One line listing the rules, e.g. "At least 8 characters, with an uppercase letter and a number."</summary>
    Public Function Describe() As String
        Dim parts As New List(Of String)
        If RequireUppercase Then parts.Add("an uppercase letter")
        If RequireNumber Then parts.Add("a number")
        If RequireSymbol Then parts.Add("a symbol (e.g. ! @ # $)")
        Dim text As String = $"At least {MinLength} characters"
        If parts.Count = 1 Then
            text &= ", with " & parts(0)
        ElseIf parts.Count > 1 Then
            text &= ", with " & String.Join(", ", parts.Take(parts.Count - 1)) & " and " & parts.Last()
        End If
        Return text & "."
    End Function

    ''' <summary>A sentence saying what is wrong with the password, or Nothing when it meets every rule.</summary>
    Public Function Problem(password As String, Optional username As String = Nothing) As String
        password = If(password, "")
        If password.Length = 0 Then Return "Enter a password."
        If password.Length > MaxLength Then Return $"Use at most {MaxLength} characters."
        If password.Length < MinLength Then Return $"Use at least {MinLength} characters."
        If RequireUppercase AndAlso Not password.Any(AddressOf Char.IsUpper) Then Return "Add at least one uppercase letter."
        If RequireNumber AndAlso Not password.Any(AddressOf Char.IsDigit) Then Return "Add at least one number."
        If RequireSymbol AndAlso Not password.Any(AddressOf IsSymbol) Then Return "Add at least one symbol (e.g. ! @ # $)."
        If Not String.IsNullOrWhiteSpace(username) AndAlso username.Trim().Length >= 3 AndAlso
           password.IndexOf(username.Trim(), StringComparison.OrdinalIgnoreCase) >= 0 Then
            Return "The password must not contain the username."
        End If
        Return Nothing
    End Function

    ''' <summary>Weak / Moderate / Strong. A password that breaks a rule is never better than Weak.</summary>
    Public Function Strength(password As String) As PasswordStrength
        password = If(password, "")
        If password.Length = 0 Then Return PasswordStrength.None
        Dim score As Integer = 0
        If password.Length >= MinLength Then score += 1
        If password.Length >= Math.Max(12, MinLength + 4) Then score += 1
        If password.Any(AddressOf Char.IsUpper) AndAlso password.Any(AddressOf Char.IsLower) Then score += 1
        If password.Any(AddressOf Char.IsDigit) Then score += 1
        If password.Any(AddressOf IsSymbol) Then score += 1
        If Problem(password) IsNot Nothing OrElse score <= 2 Then Return PasswordStrength.Weak
        If score = 3 Then Return PasswordStrength.Moderate
        Return PasswordStrength.Strong
    End Function

    Private Shared Function IsSymbol(c As Char) As Boolean
        Return Not Char.IsLetterOrDigit(c) AndAlso Not Char.IsWhiteSpace(c)
    End Function

End Class

''' <summary>Input checks shared by the screens and the services.</summary>
Public NotInheritable Class Validators

    Private Sub New()
    End Sub

    Private Shared ReadOnly EmailPattern As New Regex("^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled)
    Private Shared ReadOnly UsernamePattern As New Regex("^[A-Za-z0-9._-]{3,50}$", RegexOptions.Compiled)

    Public Shared Function IsValidEmail(email As String) As Boolean
        Return Not String.IsNullOrWhiteSpace(email) AndAlso email.Trim().Length <= 150 AndAlso EmailPattern.IsMatch(email.Trim())
    End Function

    ''' <summary>3-50 characters: letters, numbers, dot, underscore, hyphen.</summary>
    Public Shared Function IsValidUsername(username As String) As Boolean
        Return Not String.IsNullOrEmpty(username) AndAlso UsernamePattern.IsMatch(username)
    End Function

    ''' <summary>"juan.delacruz@gmail.com" → "ju•••••••••@gmail.com".</summary>
    Public Shared Function MaskEmail(email As String) As String
        If String.IsNullOrEmpty(email) Then Return ""
        Dim at As Integer = email.IndexOf("@"c)
        If at <= 0 Then Return email
        Dim name As String = email.Substring(0, at)
        Dim keep As Integer = If(name.Length <= 2, 1, 2)
        Return name.Substring(0, keep) & New String("•"c, Math.Max(3, name.Length - keep)) & email.Substring(at)
    End Function

End Class
