''' <summary>
''' Stand-in for screens that later phases build (Income, Expenses, Reports...). Says which phase brings
''' the screen and what it will do, and why the user came here (e.g. "Refresh from Billing").
''' Admin-only screens check Session.IsAdmin again here, on top of the sidebar hiding them.
''' </summary>
Public Class ucPlaceholder
    Inherits UserControl
    Implements IStudioNameScreen

    Private ReadOnly _screen As AppScreen
    Private ReadOnly _context As String
    Private _studioName As String
    Private ReadOnly _allowed As Boolean
    Private ReadOnly card As New RoundedPanel()
    Private ReadOnly btnBack As New RoundedButton()
    Private ReadOnly btnAccount As New RoundedButton()

    ''' <summary>Raised by "Back to Dashboard".</summary>
    Public Event BackRequested As EventHandler
    ''' <summary>Raised by "Open My Account" (Settings only: the administrator's way to My Account until Phase 9).</summary>
    Public Event MyAccountRequested As EventHandler

    Public Sub New(screen As AppScreen, context As String, studioName As String)
        _screen = screen
        _context = If(context, "")
        _studioName = If(studioName, "")
        _allowed = AppScreens.CanOpen(screen)

        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        BackColor = UiTheme.PageBackground
        Font = UiTheme.FontBody
        DoubleBuffered = True
        card.BackColor = UiTheme.White
        card.Radius = UiTheme.RadiusTile
        AddHandler card.Paint, AddressOf PaintCard
        btnBack.Text = "Back to Dashboard"
        btnBack.ButtonStyle = RoundedButtonStyle.Primary
        AddHandler btnBack.Click, Sub(s, e) RaiseEvent BackRequested(Me, EventArgs.Empty)
        card.Controls.Add(btnBack)
        btnAccount.Text = "Open My Account"
        btnAccount.ButtonStyle = RoundedButtonStyle.Secondary
        btnAccount.Visible = _allowed AndAlso screen = AppScreen.Settings
        AddHandler btnAccount.Click, Sub(s, e) RaiseEvent MyAccountRequested(Me, EventArgs.Empty)
        card.Controls.Add(btnAccount)
        Controls.Add(card)
        ResumeLayout(False)
    End Sub

    Private ReadOnly Property Heading As String
        Get
            Return If(_allowed, AppScreens.Title(_screen), "Administrators only")
        End Get
    End Property

    Private ReadOnly Property Body As String
        Get
            If Not _allowed Then
                Return $"{AppScreens.Title(_screen)} is available to the studio's administrator (owner) only. " &
                       "Ask the administrator if you need something from this screen."
            End If
            Dim text As String = $"This screen is built in Phase {AppScreens.Phase(_screen)}. " & AppScreens.Description(_screen)
            If _screen = AppScreen.Settings Then text &= " Your own profile and password are in My Account."
            If _context.Length > 0 Then text &= Environment.NewLine & Environment.NewLine & "You opened it from: " & _context & "."
            Return text
        End Get
    End Property

    Private Const CardWidth96 As Integer = 560
    Private Const CardPad96 As Integer = 32

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        If card Is Nothing Then Return
        Dim pad As Integer = UiHelper.Dpi(CardPad96)
        Dim cw As Integer = Math.Min(UiHelper.Dpi(CardWidth96), Math.Max(UiHelper.Dpi(320), ClientSize.Width - UiHelper.Dpi(48)))
        Dim bodyH As Integer = MeasureBody(cw - pad * 2)
        Dim iconH As Integer = UiHelper.Dpi(48)
        Dim y As Integer = pad + iconH + UiHelper.Dpi(16) + UiTheme.FontHeading.Height + UiHelper.Dpi(10) + bodyH + UiHelper.Dpi(24)
        btnBack.Bounds = New Rectangle(pad, y, UiHelper.Dpi(180), UiHelper.Dpi(42))
        btnAccount.Bounds = New Rectangle(btnBack.Right + UiHelper.Dpi(10), y, UiHelper.Dpi(170), UiHelper.Dpi(42))
        card.Size = New Size(cw, btnBack.Bottom + pad)
        Dim top As Integer = UiHelper.Dpi(24) + HeaderHeight
        card.Location = New Point(Math.Max(UiHelper.Dpi(24), (ClientSize.Width - cw) \ 2),
                                  Math.Max(top, top + (ClientSize.Height - top - card.Height) \ 3))
        Invalidate()
    End Sub

    Private ReadOnly Property HeaderHeight As Integer
        Get
            Return UiTheme.FontCaption.Height + UiHelper.Dpi(6) + UiTheme.FontGreeting.Height
        End Get
    End Property

    ''' <summary>NoPadding so the body's left edge lines up with the heading above it.</summary>
    Private Const BodyFlags As TextFormatFlags = TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding

    Private Function MeasureBody(width As Integer) As Integer
        Return TextRenderer.MeasureText(Body, UiTheme.FontBody, New Size(width, 0),
                                        BodyFlags).Height
    End Function

    ''' <summary>Screen header: "LENSYNC · STUDIO" caption and the screen title.</summary>
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim x As Integer = UiHelper.Dpi(24)
        Dim y As Integer = UiHelper.Dpi(20)
        Dim caption As String = AppInfo.ProductName.ToUpperInvariant() &
                                If(_studioName.Length > 0, "  ·  " & _studioName.ToUpperInvariant(), "")
        UiHelper.DrawSpaced(e.Graphics, caption, UiTheme.FontCaption, UiTheme.DarkGold, x, y, UiHelper.Dpi(1.8F))
        TextRenderer.DrawText(e.Graphics, AppScreens.Title(_screen), UiTheme.FontGreeting,
                              New Point(x - UiHelper.Dpi(2), y + UiTheme.FontCaption.Height + UiHelper.Dpi(6)), UiTheme.TextPrimary,
                              TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
    End Sub

    Private Sub PaintCard(sender As Object, e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Dim pad As Integer = UiHelper.Dpi(CardPad96)
        Dim w As Integer = card.Width - pad * 2
        Dim iconRect As New Rectangle(pad, pad, UiHelper.Dpi(48), UiHelper.Dpi(48))
        Using b As New SolidBrush(If(_allowed, UiTheme.Navy, UiTheme.DangerSoft))
            g.FillEllipse(b, iconRect)
        End Using
        Icons.Draw(g, If(_allowed, Icons.Construction, Icons.Warning), UiTheme.FontIconLarge,
                   If(_allowed, UiTheme.Gold, UiTheme.Danger), iconRect)
        Dim y As Integer = iconRect.Bottom + UiHelper.Dpi(16)
        TextRenderer.DrawText(g, Heading, UiTheme.FontHeading, New Point(pad - UiHelper.Dpi(1), y), UiTheme.TextPrimary,
                              TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)
        y += UiTheme.FontHeading.Height + UiHelper.Dpi(10)
        TextRenderer.DrawText(g, Body, UiTheme.FontBody, New Rectangle(pad, y, w, MeasureBody(w) + UiHelper.Dpi(4)), UiTheme.TextMuted,
                              BodyFlags)
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        Invalidate()
    End Sub

    ''' <summary>The studio name arrived after the screen opened (frmMain loads the settings after it is shown).</summary>
    Public Sub SetStudioName(studioName As String) Implements IStudioNameScreen.SetStudioName
        _studioName = If(studioName, "")
        Invalidate()
    End Sub

End Class
