''' <summary>
''' Base for the card-style pop-ups built in code (Sign up, Forgot password, Change password):
''' gold accent line, small caption, title, subtitle, a vertical stack of rows, an inline notice and
''' a two-button footer (secondary left, primary right). The dialog sizes itself to its rows and
''' stays centered on its owner when a row appears or disappears.
''' Subclasses add rows with AddField / AddRow and override OnPrimaryClick / OnSecondaryClick.
''' All sizes are logical (100%) pixels passed through UiHelper.Dpi, so AutoScaleMode is None.
''' </summary>
Public Class frmCardDialog
    Inherits frmBaseDialog

    ''' <summary>Width of the content column in logical pixels. Set it in the subclass constructor before adding rows.</summary>
    Protected Property ContentWidth96 As Integer = 380
    Private Const PadX96 As Integer = 32
    Private Const PadTop96 As Integer = 26
    Private Const PadBottom96 As Integer = 26

    Private ReadOnly pnlAccent As New Panel()
    Protected ReadOnly lblCaption As New Label()
    Protected ReadOnly lblTitle As New Label()
    Protected ReadOnly lblSubtitle As New Label()
    Protected ReadOnly ntcMessage As New NoticeBar()
    Protected ReadOnly btnPrimary As New RoundedButton()
    Protected ReadOnly btnSecondary As New RoundedButton()

    Private ReadOnly _rows As New List(Of StackRow)
    Private ReadOnly _hidden As New HashSet(Of Control)
    Private _busy As Boolean
    Private _primaryText As String = ""
    Private _laidOutOnce As Boolean
    Private _noticeShown As Boolean

    Private NotInheritable Class StackRow
        Public Control As Control
        Public Gap As Integer
        Public Height As Func(Of Integer, Integer)
    End Class

    Public Sub New()
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        KeyPreview = True

        pnlAccent.BackColor = UiTheme.Gold
        pnlAccent.Dock = DockStyle.Top
        pnlAccent.Height = UiHelper.Dpi(4)

        lblCaption.UseMnemonic = False   ' "Backup & Restore" must keep its &
        lblTitle.UseMnemonic = False
        lblSubtitle.UseMnemonic = False
        lblCaption.Font = UiTheme.FontCaption
        lblCaption.ForeColor = UiTheme.DarkGold
        lblCaption.AutoSize = True

        lblTitle.Font = UiTheme.FontTitle
        lblTitle.ForeColor = UiTheme.TextPrimary
        lblTitle.AutoSize = True

        lblSubtitle.Font = UiTheme.FontBody
        lblSubtitle.ForeColor = UiTheme.TextMuted
        lblSubtitle.AutoSize = False

        btnPrimary.ButtonStyle = RoundedButtonStyle.Primary
        btnSecondary.ButtonStyle = RoundedButtonStyle.Secondary
        AddHandler btnPrimary.Click, Sub(s, e) If Not _busy Then OnPrimaryClick()
        AddHandler btnSecondary.Click, Sub(s, e) If Not _busy Then OnSecondaryClick()
        AcceptButton = btnPrimary

        Controls.Add(pnlAccent)
        Controls.AddRange(New Control() {lblCaption, lblTitle, lblSubtitle, ntcMessage, btnPrimary, btnSecondary})
        ResumeLayout(False)
    End Sub

#Region "Building"

    Protected Sub SetHeader(caption As String, title As String, subtitle As String)
        lblCaption.Text = If(caption, "").ToUpperInvariant()
        lblTitle.Text = If(title, "")
        lblSubtitle.Text = If(subtitle, "")
        RelayoutCard()
    End Sub

    Protected Sub SetButtons(primaryText As String, secondaryText As String)
        _primaryText = primaryText
        If Not _busy Then btnPrimary.Text = primaryText
        btnSecondary.Text = secondaryText
    End Sub

    ''' <summary>Adds a control as the next row. height(width) returns its height in real pixels; Nothing = keep its own.</summary>
    Protected Sub AddRow(control As Control, gapAfter96 As Integer, Optional height As Func(Of Integer, Integer) = Nothing)
        _rows.Add(New StackRow With {.Control = control, .Gap = gapAfter96, .Height = height})
        Controls.Add(control)
    End Sub

    ''' <summary>Caption label + rounded input, as two rows. Returns the caption label.</summary>
    Protected Function AddField(caption As String, box As RoundedTextBox, Optional gapAfter96 As Integer = 14) As Label
        Dim lbl As New Label With {.Text = caption, .Font = UiTheme.FontLabel, .ForeColor = UiTheme.TextPrimary, .AutoSize = True}
        AddRow(lbl, 5)
        box.Height = UiHelper.Dpi(40)
        AddRow(box, gapAfter96)
        Return lbl
    End Function

    ''' <summary>Two caption + input fields side by side, as one row (halves of the content width).</summary>
    Protected Sub AddFieldPair(caption1 As String, box1 As RoundedTextBox, caption2 As String, box2 As RoundedTextBox,
                               Optional gapAfter96 As Integer = 14)
        AddControlPair(caption1, box1, caption2, box2, gapAfter96)
    End Sub

    ''' <summary>
    ''' Two caption + control fields side by side (any 40 px control: text boxes, drop-downs...). A caption of Nothing
    ''' leaves that half empty. Returns the row's host panel.
    ''' </summary>
    Protected Function AddControlPair(caption1 As String, box1 As Control, caption2 As String, box2 As Control,
                                      Optional gapAfter96 As Integer = 14) As Panel
        Dim host As New Panel With {.BackColor = UiTheme.White}
        Dim lbl1 As New Label With {.Text = caption1, .Font = UiTheme.FontLabel, .ForeColor = UiTheme.TextPrimary, .AutoSize = True}
        Dim lbl2 As New Label With {.Text = caption2, .Font = UiTheme.FontLabel, .ForeColor = UiTheme.TextPrimary, .AutoSize = True}
        box1.Height = UiHelper.Dpi(40)
        host.Controls.AddRange(New Control() {lbl1, box1})
        If box2 IsNot Nothing Then
            box2.Height = UiHelper.Dpi(40)
            lbl2.Text = If(caption2, "")
            host.Controls.AddRange(New Control() {lbl2, box2})
        End If
        AddHandler host.Layout,
            Sub(s, e)
                Dim gap As Integer = UiHelper.Dpi(12)
                Dim half As Integer = (host.Width - gap) \ 2
                Dim boxTop As Integer = lbl1.PreferredHeight + UiHelper.Dpi(5)
                lbl1.Location = New Point(0, 0)
                box1.Bounds = New Rectangle(0, boxTop, half, box1.Height)
                If box2 IsNot Nothing Then
                    lbl2.Location = New Point(half + gap, 0)
                    box2.Bounds = New Rectangle(half + gap, boxTop, host.Width - half - gap, box2.Height)
                End If
            End Sub
        AddRow(host, gapAfter96, Function(w) lbl1.PreferredHeight + UiHelper.Dpi(5) + box1.Height)
        For Each b In {box1, box2}
            Dim tb As RoundedTextBox = TryCast(b, RoundedTextBox)
            If tb IsNot Nothing Then _pairedBoxes.Add(tb)
        Next
        Return host
    End Function

    Private ReadOnly _pairedBoxes As New List(Of RoundedTextBox)

    ''' <summary>Two controls on one row: one on the left, one right-aligned (e.g. two checkboxes).</summary>
    Protected Function AddPair(leftControl As Control, rightControl As Control, gapAfter96 As Integer) As Panel
        Dim host As New Panel With {.BackColor = UiTheme.White}
        host.Controls.Add(leftControl)
        If rightControl IsNot Nothing Then host.Controls.Add(rightControl)
        AddHandler host.Layout,
            Sub(s, e)
                leftControl.Location = New Point(0, (host.Height - leftControl.Height) \ 2)
                If rightControl IsNot Nothing Then
                    rightControl.Location = New Point(host.Width - rightControl.Width, (host.Height - rightControl.Height) \ 2)
                End If
            End Sub
        AddRow(host, gapAfter96,
               Function(w) Math.Max(leftControl.Height, If(rightControl Is Nothing, 0, rightControl.Height)))
        Return host
    End Function

    Protected Shared Function NewCheckBox(text As String) As CheckBox
        Return New CheckBox With {
            .Text = text, .AutoSize = True, .Font = UiTheme.FontSmall, .ForeColor = UiTheme.TextPrimary,
            .BackColor = UiTheme.White, .Cursor = Cursors.Hand, .UseVisualStyleBackColor = False}
    End Function

    ''' <summary>Shows or hides a row (and its gap). Use this instead of Visible so the card resizes.</summary>
    Protected Sub SetRowVisible(control As Control, visible As Boolean)
        If visible Then _hidden.Remove(control) Else _hidden.Add(control)
        control.Visible = visible
        RelayoutCard()
    End Sub

#End Region

#Region "Messages and busy state"

    Protected Sub ShowNotice(kind As MessageKind, message As String)
        ntcMessage.Width = UiHelper.Dpi(ContentWidth96)
        ntcMessage.ShowMessage(kind, message)
        _noticeShown = True
        RelayoutCard()
    End Sub

    Protected Sub HideNotice()
        If Not _noticeShown AndAlso _laidOutOnce Then Return
        ntcMessage.HideMessage()
        _noticeShown = False
        RelayoutCard()
    End Sub

    Protected ReadOnly Property IsBusy As Boolean
        Get
            Return _busy
        End Get
    End Property

    ''' <summary>Disables the buttons and shows busyText on the primary button while work runs.</summary>
    Protected Overridable Sub SetBusy(busy As Boolean, Optional busyText As String = Nothing)
        _busy = busy
        btnPrimary.Enabled = Not busy
        btnSecondary.Enabled = Not busy
        btnPrimary.Text = If(busy AndAlso busyText IsNot Nothing, busyText, _primaryText)
        UseWaitCursor = busy
    End Sub

    ''' <summary>Turns the error border on for the given boxes and off for every other input.</summary>
    Protected Sub MarkErrors(ParamArray boxes As RoundedTextBox())
        For Each row In _rows
            Dim box = TryCast(row.Control, RoundedTextBox)
            If box IsNot Nothing Then box.HasError = boxes.Contains(box)
        Next
        For Each box In _pairedBoxes
            box.HasError = boxes.Contains(box)
        Next
        If boxes.Length > 0 Then boxes(0).Focus()
    End Sub

#End Region

#Region "Layout"

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        RelayoutCard()
    End Sub

    ''' <summary>Positions every row from the top and resizes the dialog to fit.</summary>
    Protected Sub RelayoutCard()
        If _rows Is Nothing Then Return   ' called from the base constructor before fields exist
        Dim padX As Integer = UiHelper.Dpi(PadX96)
        Dim w As Integer = UiHelper.Dpi(ContentWidth96)
        Dim y As Integer = pnlAccent.Height + UiHelper.Dpi(PadTop96)

        If lblCaption.Text.Length > 0 Then
            lblCaption.Visible = True
            lblCaption.Location = New Point(padX, y)
            y += lblCaption.PreferredHeight + UiHelper.Dpi(4)
        Else
            lblCaption.Visible = False
        End If
        lblTitle.Location = New Point(padX - UiHelper.Dpi(2), y)
        y += lblTitle.PreferredHeight + UiHelper.Dpi(4)
        If lblSubtitle.Text.Length > 0 Then
            Dim sz As Size = TextRenderer.MeasureText(lblSubtitle.Text, lblSubtitle.Font, New Size(w, 0),
                                                      TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
            lblSubtitle.Visible = True
            lblSubtitle.Bounds = New Rectangle(padX, y, w, sz.Height + UiHelper.Dpi(2))
            y = lblSubtitle.Bottom
        Else
            lblSubtitle.Visible = False
        End If
        y += UiHelper.Dpi(20)

        For Each row In _rows
            If _hidden.Contains(row.Control) Then Continue For
            Dim h As Integer = If(row.Height Is Nothing, row.Control.Height, row.Height(w))
            row.Control.Bounds = New Rectangle(padX, y, w, h)
            y += h + UiHelper.Dpi(row.Gap)
        Next

        If _noticeShown Then
            ntcMessage.Bounds = New Rectangle(padX, y, w, ntcMessage.PreferredHeightFor(w))
            y += ntcMessage.Height + UiHelper.Dpi(14)
        End If

        y += UiHelper.Dpi(4)
        Dim btnH As Integer = UiHelper.Dpi(44)
        Dim btnGap As Integer = UiHelper.Dpi(10)
        Dim half As Integer = (w - btnGap) \ 2
        btnSecondary.Bounds = New Rectangle(padX, y, half, btnH)
        btnPrimary.Bounds = New Rectangle(padX + half + btnGap, y, w - half - btnGap, btnH)
        y += btnH + UiHelper.Dpi(PadBottom96)

        Dim newSize As New Size(w + padX * 2, y)
        If ClientSize <> newSize Then
            Dim oldHeight As Integer = Height
            ClientSize = newSize
            ' Once on screen, grow/shrink around the middle so it stays centered on the owner.
            If _laidOutOnce AndAlso Visible Then Top -= (Height - oldHeight) \ 2
        End If
        _laidOutOnce = True
    End Sub

#End Region

#Region "Buttons"

    Protected Overridable Sub OnPrimaryClick()
    End Sub

    ''' <summary>Default: close with Cancel.</summary>
    Protected Overridable Sub OnSecondaryClick()
        DialogResult = DialogResult.Cancel
        Close()
    End Sub

    Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
        If keyData = Keys.Escape AndAlso Not _busy Then
            OnSecondaryClick()
            Return True
        End If
        Return MyBase.ProcessCmdKey(msg, keyData)
    End Function

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        ' Don't let the title-bar X close the dialog in the middle of a database / email call.
        If _busy AndAlso e.CloseReason = CloseReason.UserClosing Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

#End Region

    ''' <summary>Small helper for subclasses: a rounded input with placeholder and max length.</summary>
    Protected Shared Function NewInput(placeholder As String, maxLength As Integer, Optional password As Boolean = False) As RoundedTextBox
        Return New RoundedTextBox With {.PlaceholderText = placeholder, .MaxLength = maxLength, .UseSystemPasswordChar = password}
    End Function

End Class
