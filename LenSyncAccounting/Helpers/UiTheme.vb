''' <summary>
''' Every color and font the app uses (navy / white / gold theme from CLAUDE.md).
''' Forms and controls read from here; no hard-coded colors anywhere else.
''' </summary>
Public NotInheritable Class UiTheme

    Private Sub New()
    End Sub

#Region "Colors"

    ''' <summary>Sidebar, header bars, primary buttons, main chart series.</summary>
    Public Shared ReadOnly Navy As Color = ColorTranslator.FromHtml("#0B1F3A")
    ''' <summary>Borders and dividers drawn on navy surfaces.</summary>
    Public Shared ReadOnly NavyBorder As Color = ColorTranslator.FromHtml("#1E3558")
    ''' <summary>Secondary blue.</summary>
    Public Shared ReadOnly SecondaryBlue As Color = ColorTranslator.FromHtml("#3B5B8C")

    ''' <summary>Active menu item, highlights, accent lines, second chart series, icons on navy.</summary>
    Public Shared ReadOnly Gold As Color = ColorTranslator.FromHtml("#C9A227")
    ''' <summary>Gold TEXT on white (plain gold text on white is unreadable).</summary>
    Public Shared ReadOnly DarkGold As Color = ColorTranslator.FromHtml("#8A6A12")
    ''' <summary>Warning / highlighted tiles.</summary>
    Public Shared ReadOnly LightGold As Color = ColorTranslator.FromHtml("#FBF3DC")

    ''' <summary>Cards and inputs.</summary>
    Public Shared ReadOnly White As Color = ColorTranslator.FromHtml("#FFFFFF")
    ''' <summary>Page (window) background behind the cards.</summary>
    Public Shared ReadOnly PageBackground As Color = ColorTranslator.FromHtml("#F2F4F8")

    Public Shared ReadOnly TextPrimary As Color = ColorTranslator.FromHtml("#1B2A41")
    Public Shared ReadOnly TextMuted As Color = ColorTranslator.FromHtml("#5B6B82")
    Public Shared ReadOnly CardBorder As Color = ColorTranslator.FromHtml("#E3E8F0")

    ''' <summary>Paid, income, connected.</summary>
    Public Shared ReadOnly Success As Color = ColorTranslator.FromHtml("#1F7A4D")
    ''' <summary>Unpaid, expense, errors.</summary>
    Public Shared ReadOnly Danger As Color = ColorTranslator.FromHtml("#B4442E")

    ''' <summary>Text drawn on navy surfaces.</summary>
    Public Shared ReadOnly TextOnNavy As Color = White
    ''' <summary>Secondary text on navy (captions, taglines): white mixed into navy.</summary>
    Public Shared ReadOnly TextOnNavyMuted As Color = UiHelper.Blend(White, Navy, 0.38F)

    ' Soft fills for inline notices (derived from the colors above, so the palette stays in one place).
    Public Shared ReadOnly DangerSoft As Color = UiHelper.Blend(Danger, White, 0.9F)
    Public Shared ReadOnly SuccessSoft As Color = UiHelper.Blend(Success, White, 0.9F)
    Public Shared ReadOnly InfoSoft As Color = UiHelper.Blend(SecondaryBlue, White, 0.9F)

    ' Dashboard (Bento grid) shades, all mixed from the palette above.
    ''' <summary>Hover fill of sidebar items on navy.</summary>
    Public Shared ReadOnly NavyHover As Color = UiHelper.Blend(Navy, White, 0.08F)
    ''' <summary>Thin grid lines and empty bar tracks on white tiles.</summary>
    Public Shared ReadOnly TrackOnWhite As Color = UiHelper.Blend(CardBorder, White, 0.35F)
    ''' <summary>Empty progress track drawn on the navy Net Income tile.</summary>
    Public Shared ReadOnly TrackOnNavy As Color = NavyBorder
    ''' <summary>Row hover on white tiles.</summary>
    Public Shared ReadOnly RowHover As Color = UiHelper.Blend(PageBackground, White, 0.35F)
    ''' <summary>Border of the light gold (highlighted) tile.</summary>
    Public Shared ReadOnly LightGoldBorder As Color = UiHelper.Blend(Gold, White, 0.7F)
    ''' <summary>Readable green / red text on navy (plain Success / Danger are too dark there).</summary>
    Public Shared ReadOnly SuccessOnNavy As Color = UiHelper.Blend(Success, White, 0.5F)
    Public Shared ReadOnly DangerOnNavy As Color = UiHelper.Blend(Danger, White, 0.45F)
    ''' <summary>Pill / chip fill on navy.</summary>
    Public Shared ReadOnly ChipOnNavy As Color = UiHelper.Blend(Navy, White, 0.1F)

    ' Record grids (Income, Expenses), mixed from the palette above.
    ''' <summary>Column header strip of grids on white cards.</summary>
    Public Shared ReadOnly GridHeader As Color = PageBackground
    ''' <summary>Selected grid row.</summary>
    Public Shared ReadOnly GridSelection As Color = UiHelper.Blend(SecondaryBlue, White, 0.8F)
    ''' <summary>Row tint: imported but not verified yet (not in any total).</summary>
    Public Shared ReadOnly RowUnverified As Color = UiHelper.Blend(LightGold, White, 0.3F)
    ''' <summary>Row tint: flagged as a likely duplicate.</summary>
    Public Shared ReadOnly RowDuplicate As Color = UiHelper.Blend(Danger, White, 0.94F)
    ''' <summary>Text of resolved (soft-deleted) rows.</summary>
    Public Shared ReadOnly TextDisabled As Color = UiHelper.Blend(TextMuted, White, 0.35F)

    ' Login screen and modern inputs, mixed from the palette above.
    ''' <summary>Darkest stop of the login brand panel's gradient.</summary>
    Public Shared ReadOnly NavyDeep As Color = UiHelper.Blend(Navy, Color.Black, 0.35F)
    ''' <summary>Lightest stop of the login brand panel's gradient.</summary>
    Public Shared ReadOnly NavyLift As Color = UiHelper.Blend(Navy, SecondaryBlue, 0.38F)
    ''' <summary>Frosted-glass fill and edge of cards drawn on navy.</summary>
    Public Shared ReadOnly GlassOnNavy As Color = Color.FromArgb(18, White)
    Public Shared ReadOnly GlassBorderOnNavy As Color = Color.FromArgb(38, White)
    ''' <summary>Soft ring around a focused input.</summary>
    Public Shared ReadOnly FocusHalo As Color = UiHelper.Blend(SecondaryBlue, White, 0.7F)
    ''' <summary>Fill of a "soft" input while it is not focused.</summary>
    Public Shared ReadOnly InputSoftFill As Color = UiHelper.Blend(PageBackground, White, 0.25F)
    ''' <summary>Track of a switch that is off.</summary>
    Public Shared ReadOnly ToggleOff As Color = UiHelper.Blend(CardBorder, TextMuted, 0.3F)
    ''' <summary>Scroll bar thumb at rest (slim, soft grey-blue).</summary>
    Public Shared ReadOnly ScrollThumb As Color = UiHelper.Blend(TextMuted, White, 0.55F)
    ''' <summary>Scroll bar thumb under the mouse.</summary>
    Public Shared ReadOnly ScrollThumbHover As Color = UiHelper.Blend(SecondaryBlue, White, 0.2F)
    ''' <summary>Scroll bar thumb while dragged.</summary>
    Public Shared ReadOnly ScrollThumbDrag As Color = Navy
    ''' <summary>Scroll bar track, shown only while the mouse is over the bar.</summary>
    Public Shared ReadOnly ScrollTrack As Color = Color.FromArgb(160, CardBorder)

    ' Window caption strip (frmBorderlessWindow): the window buttons at the top right of the main window.
    ''' <summary>Fill of the caption strip: the page background, so it blends into every screen.</summary>
    Public Shared ReadOnly CaptionBackground As Color = PageBackground
    ''' <summary>Minimize / maximize glyphs, and the close glyph at rest.</summary>
    Public Shared ReadOnly CaptionGlyph As Color = TextPrimary
    ''' <summary>Thin divider before the window buttons.</summary>
    Public Shared ReadOnly CaptionDivider As Color = CardBorder
    ''' <summary>Minimize / maximize under the mouse (light grey) and pressed.</summary>
    Public Shared ReadOnly CaptionButtonHover As Color = UiHelper.Blend(CardBorder, TextMuted, 0.12F)
    Public Shared ReadOnly CaptionButtonPressed As Color = UiHelper.Blend(CardBorder, TextMuted, 0.28F)
    ''' <summary>Close under the mouse (the Windows close red, white glyph) and pressed (darker red).</summary>
    Public Shared ReadOnly CaptionCloseHover As Color = ColorTranslator.FromHtml("#E81123")
    Public Shared ReadOnly CaptionClosePressed As Color = UiHelper.Blend(CaptionCloseHover, Color.Black, 0.2F)
    Public Shared ReadOnly CaptionCloseGlyph As Color = White

#End Region

#Region "Fonts"
    ' Shared for the life of the app: never Dispose these.

    Public Const FontFamilyName As String = "Segoe UI"
    Public Const FontFamilySemibold As String = "Segoe UI Semibold"

    ''' <summary>Default text in forms, grids and inputs.</summary>
    Public Shared ReadOnly FontBody As New Font(FontFamilyName, 10.0F, FontStyle.Regular)
    ''' <summary>Captions, hints, small labels.</summary>
    Public Shared ReadOnly FontSmall As New Font(FontFamilyName, 9.0F, FontStyle.Regular)
    ''' <summary>Field captions above inputs.</summary>
    Public Shared ReadOnly FontLabel As New Font(FontFamilySemibold, 9.5F, FontStyle.Regular)
    ''' <summary>Button text.</summary>
    Public Shared ReadOnly FontButton As New Font(FontFamilySemibold, 10.0F, FontStyle.Regular)
    ''' <summary>Card / section headings.</summary>
    Public Shared ReadOnly FontHeading As New Font(FontFamilySemibold, 14.0F, FontStyle.Regular)
    ''' <summary>Screen titles.</summary>
    Public Shared ReadOnly FontTitle As New Font(FontFamilyName, 20.0F, FontStyle.Bold)
    ''' <summary>App name in the window header.</summary>
    Public Shared ReadOnly FontBrand As New Font(FontFamilyName, 15.0F, FontStyle.Bold)
    ''' <summary>Big ₱ amounts on KPI tiles.</summary>
    Public Shared ReadOnly FontAmountLarge As New Font(FontFamilyName, 26.0F, FontStyle.Bold)
    ''' <summary>Large page heading on the login / auth screens ("Welcome back").</summary>
    Public Shared ReadOnly FontTitleLarge As New Font(FontFamilyName, 22.0F, FontStyle.Bold)
    ''' <summary>Small letter-spaced captions ("LOG IN", "STEP 1 OF 3").</summary>
    Public Shared ReadOnly FontCaption As New Font(FontFamilySemibold, 8.5F, FontStyle.Regular)
    ''' <summary>Bold body text (studio name on the login brand panel).</summary>
    Public Shared ReadOnly FontBodyBold As New Font(FontFamilySemibold, 10.5F, FontStyle.Regular)
    ''' <summary>Big headline on the login brand panel.</summary>
    Public Shared ReadOnly FontDisplay As New Font(FontFamilyName, 30.0F, FontStyle.Bold)

    ' Dashboard
    ''' <summary>The Net Income amount on the big navy tile.</summary>
    Public Shared ReadOnly FontAmountHero As New Font(FontFamilyName, 30.0F, FontStyle.Bold)
    ''' <summary>Amounts on the small KPI tiles.</summary>
    Public Shared ReadOnly FontAmountTile As New Font(FontFamilyName, 17.0F, FontStyle.Bold)
    ''' <summary>KPI amount when the full-size one doesn't fit the tile (narrow tiles, large amounts).</summary>
    Public Shared ReadOnly FontAmountTileSmall As New Font(FontFamilyName, 14.0F, FontStyle.Bold)
    ''' <summary>Tile titles ("Income vs Expenses", "Needs attention").</summary>
    Public Shared ReadOnly FontTileTitle As New Font(FontFamilySemibold, 11.0F, FontStyle.Regular)
    ''' <summary>Screen greeting ("Good morning, Liza").</summary>
    Public Shared ReadOnly FontGreeting As New Font(FontFamilyName, 18.0F, FontStyle.Bold)
    ''' <summary>Small labels under the sidebar icons.</summary>
    Public Shared ReadOnly FontSidebar As New Font(FontFamilySemibold, 8.0F, FontStyle.Regular)

    ''' <summary>Icon font: Segoe Fluent Icons (Windows 11), else Segoe MDL2 Assets (Windows 10). Same code points.</summary>
    Public Shared ReadOnly IconFontFamily As String = PickIconFont()
    Public Shared ReadOnly FontIconLarge As New Font(IconFontFamily, 15.0F, FontStyle.Regular)
    Public Shared ReadOnly FontIcon As New Font(IconFontFamily, 11.0F, FontStyle.Regular)
    Public Shared ReadOnly FontIconSmall As New Font(IconFontFamily, 9.0F, FontStyle.Regular)
    ''' <summary>Window button glyphs (minimize / maximize / restore / close): 10 px like the Windows caption.</summary>
    Public Shared ReadOnly FontIconCaption As New Font(IconFontFamily, 7.5F, FontStyle.Regular)

    Private Shared Function PickIconFont() As String
        Using fonts As New Drawing.Text.InstalledFontCollection()
            Dim names As String() = fonts.Families.Select(Function(f) f.Name).ToArray()
            For Each candidate In {"Segoe Fluent Icons", "Segoe MDL2 Assets"}
                If names.Contains(candidate) Then Return candidate
            Next
        End Using
        Return "Segoe UI Symbol"
    End Function

#End Region

#Region "Shape"
    ' Logical pixels at 100% scaling; controls pass them through UiHelper.Dpi().

    ''' <summary>Rounded corner radius of tiles and cards (spec: 16-20 px).</summary>
    Public Const RadiusTile As Integer = 18
    ''' <summary>Rounded corner radius of inputs and buttons (spec: 10-12 px).</summary>
    Public Const RadiusInput As Integer = 10
    ''' <summary>Gap between dashboard tiles.</summary>
    Public Const TileGap As Integer = 16

#End Region

End Class
