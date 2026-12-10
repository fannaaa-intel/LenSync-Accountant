''' <summary>
''' Icon glyphs from the Windows icon font (UiTheme.IconFontFamily: Segoe Fluent Icons / Segoe MDL2 Assets).
''' Drawing them as text keeps them sharp at any DPI and needs no image files.
''' </summary>
Public NotInheritable Class Icons

    Private Sub New()
    End Sub

    Public Const Home As String = ChrW(&HE80F)
    Public Const Income As String = ChrW(&HE9D2)        ' AreaChart
    Public Const Expenses As String = ChrW(&HE8C7)      ' PaymentCard
    Public Const Reports As String = ChrW(&HE9F9)       ' ReportDocument
    Public Const Users As String = ChrW(&HE716)         ' People
    Public Const Settings As String = ChrW(&HE713)
    Public Const Account As String = ChrW(&HE77B)       ' Contact
    Public Const Logout As String = ChrW(&HE7E8)        ' PowerButton
    Public Const Search As String = ChrW(&HE721)
    Public Const Add As String = ChrW(&HE710)
    Public Const Refresh As String = ChrW(&HE72C)
    Public Const Document As String = ChrW(&HE8A5)
    Public Const ArrowIn As String = ChrW(&HE74B)       ' Down arrow: money coming in
    Public Const ArrowOut As String = ChrW(&HE74A)      ' Up arrow: money going out
    Public Const Warning As String = ChrW(&HE7BA)
    Public Const Bell As String = ChrW(&HEA8F)
    Public Const CheckList As String = ChrW(&HE9D5)
    Public Const Copy As String = ChrW(&HE8C8)
    Public Const Journal As String = ChrW(&HE82D)       ' Dictionary / book
    Public Const ChevronRight As String = ChrW(&HE76C)
    Public Const Clear As String = ChrW(&HE711)         ' Cancel (X)
    Public Const Construction As String = ChrW(&HE822)  ' Placeholder screens
    Public Const ChevronDown As String = ChrW(&HE70D)   ' Drop-down lists
    Public Const Calendar As String = ChrW(&HE787)      ' Date pickers
    Public Const Lock As String = ChrW(&HE72E)          ' Password fields
    Public Const View As String = ChrW(&HE890)          ' Show password
    Public Const Hide As String = ChrW(&HED1A)          ' Hide password
    Public Const Camera As String = ChrW(&HE722)        ' Studio placeholder when there is no logo
    Public Const More As String = ChrW(&HE712)          ' Ellipsis: overflow menus
    Public Const Download As String = ChrW(&HE896)      ' Export
    Public Const Print As String = ChrW(&HE749)
    Public Const Close As String = ChrW(&HE8BB)         ' ChromeClose: close a screen
    Public Const Filter As String = ChrW(&HE71C)
    Public Const Tag As String = ChrW(&HE8EC)           ' Category / service filters
    Public Const Wallet As String = ChrW(&HE8C7)        ' Payment method filter
    Public Const Shield As String = ChrW(&HEA18)        ' Review (verified) filter
    Public Const Mail As String = ChrW(&HE715)          ' Settings > Email
    Public Const Save As String = ChrW(&HE74E)          ' Backup
    Public Const Info As String = ChrW(&HE946)          ' System information
    Public Const History As String = ChrW(&HE81C)       ' Audit trail
    Public Const Calculator As String = ChrW(&HE8EF)    ' Settings > Accounting
    Public Const Folder As String = ChrW(&HE8B7)        ' Browse for a folder
    Public Const Edit As String = ChrW(&HE70F)
    Public Const Upload As String = ChrW(&HE898)        ' Upload a logo
    Public Const ChromeMinimize As String = ChrW(&HE921) ' Window buttons (CaptionBar)
    Public Const ChromeMaximize As String = ChrW(&HE922)
    Public Const ChromeRestore As String = ChrW(&HE923)

    ''' <summary>Draws a glyph centered in a rectangle.</summary>
    Public Shared Sub Draw(g As Graphics, glyph As String, font As Font, color As Color, bounds As Rectangle)
        TextRenderer.DrawText(g, glyph, font, bounds, color,
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or
                              TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine)
    End Sub

End Class
