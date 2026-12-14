Imports MySql.Data.MySqlClient

''' <summary>
''' A white rounded card of a Settings section: gold accent, title and one-line note, then rows of fields laid out
''' in two columns (a "half" field shares its row with the next half field), full-width rows (grids, hints,
''' toggles), an optional notice and a right-aligned button row. Arrange(width) places everything and returns the
''' card's height, so the section can stack its cards.
''' </summary>
Public Class SettingsCard
    Inherits RoundedPanel

    Private Const Pad96 As Integer = 24
    Private Const FieldHeight96 As Integer = 40

    Private NotInheritable Class Item
        Public Caption As Label
        Public Control As Control
        Public Half As Boolean
        ''' <summary>Height for a given width (real pixels); Nothing = 40 px field.</summary>
        Public Height As Func(Of Integer, Integer)
        Public Gap As Integer = 14
        Public Buttons As Control()
        Public ButtonsLeft As Boolean
        Public Side As Control
    End Class

    Private ReadOnly _items As New List(Of Item)
    Private _title As String = ""
    Private _note As String = ""

    Public Sub New(title As String, note As String)
        _title = If(title, "")
        _note = If(note, "")
        BackColor = UiTheme.White
        Radius = UiTheme.RadiusTile
        UiHelper.SetDoubleBuffered(Me)
    End Sub

    Public Property Title As String
        Get
            Return _title
        End Get
        Set(value As String)
            _title = If(value, "")
            Invalidate()
        End Set
    End Property

    Public Property Note As String
        Get
            Return _note
        End Get
        Set(value As String)
            _note = If(value, "")
            Invalidate()
        End Set
    End Property

    Private Shared Function NewCaption(text As String) As Label
        Return New Label With {.Text = text, .Font = UiTheme.FontLabel, .ForeColor = UiTheme.TextPrimary, .AutoSize = True, .BackColor = UiTheme.White, .UseMnemonic = False}
    End Function

    ''' <summary>Caption above a 40 px control (text box, drop-down...). half = shares the row with the next half field.</summary>
    Public Function AddField(caption As String, control As Control, Optional half As Boolean = True) As Label
        Dim lbl As Label = If(caption Is Nothing, Nothing, NewCaption(caption))
        If lbl IsNot Nothing Then Controls.Add(lbl)
        control.AccessibleName = If(control.AccessibleName, caption)
        Controls.Add(control)
        _items.Add(New Item With {.Caption = lbl, .Control = control, .Half = half})
        Return lbl
    End Function

    ''' <summary>A full-width 40 px field with a button at its right end (e.g. a folder box + Browse).</summary>
    Public Sub AddFieldWithButton(caption As String, control As Control, side As Control)
        Dim lbl As Label = If(caption Is Nothing, Nothing, NewCaption(caption))
        If lbl IsNot Nothing Then Controls.Add(lbl)
        control.AccessibleName = If(control.AccessibleName, caption)
        Controls.Add(control)
        Controls.Add(side)
        _items.Add(New Item With {.Caption = lbl, .Control = control, .Side = side})
    End Sub

    ''' <summary>A full-width control with its own height (grid, toggle, preview...).</summary>
    Public Sub AddFull(control As Control, height As Func(Of Integer, Integer), Optional gap96 As Integer = 14, Optional caption As String = Nothing)
        Dim lbl As Label = If(caption Is Nothing, Nothing, NewCaption(caption))
        If lbl IsNot Nothing Then Controls.Add(lbl)
        Controls.Add(control)
        _items.Add(New Item With {.Caption = lbl, .Control = control, .Height = height, .Gap = gap96})
    End Sub

    ''' <summary>A muted, wrapping hint line across the card. Returns the label (its text can change later).</summary>
    Public Function AddHint(text As String, Optional gap96 As Integer = 14) As Label
        Dim lbl As New Label With {.Text = text, .Font = UiTheme.FontSmall, .ForeColor = UiTheme.TextMuted, .BackColor = UiTheme.White, .AutoSize = False, .UseMnemonic = False}
        AddFull(lbl, Function(w) TextRenderer.MeasureText(If(lbl.Text, ""), lbl.Font, New Size(w, 0),
                                                           TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix).Height + UiHelper.Dpi(2), gap96)
        Return lbl
    End Function

    ''' <summary>A toggle switch with a hint under it.</summary>
    Public Sub AddToggle(toggle As ToggleSwitch, hint As String)
        toggle.BackColor = UiTheme.White
        toggle.Font = UiTheme.FontLabel
        AddFull(toggle, Function(w) If(toggle.Visible, toggle.GetPreferredSize(Size.Empty).Height, 0), If(String.IsNullOrEmpty(hint), 14, 2))
        If Not String.IsNullOrEmpty(hint) Then AddHint(hint, 14).Padding = New Padding(UiHelper.Dpi(46), 0, 0, 0)
    End Sub

    ''' <summary>The card's notice (hidden until ShowMessage; HideNotice hides it).</summary>
    Public Sub AddNotice(notice As NoticeBar)
        notice.Visible = False
        AddFull(notice, Function(w) If(notice.Visible, notice.PreferredHeightFor(w), 0), 12)
    End Sub

    ''' <summary>A row of buttons, right-aligned (or left-aligned), 40 px high.</summary>
    Public Sub AddButtons(alignLeft As Boolean, ParamArray buttons As Control())
        For Each b In buttons
            Controls.Add(b)
        Next
        _items.Add(New Item With {.Buttons = buttons, .ButtonsLeft = alignLeft, .Gap = 0})
    End Sub

    Public Shared ReadOnly Property TitleHeight As Integer
        Get
            Return UiTheme.FontHeading.Height + UiHelper.Dpi(4) + UiTheme.FontSmall.Height + UiHelper.Dpi(18)
        End Get
    End Property

    ''' <summary>Places the rows for the given card width and returns the height the card needs.</summary>
    Public Function Arrange(width As Integer, measureOnly As Boolean) As Integer
        Dim pad As Integer = UiHelper.Dpi(Pad96)
        Dim inner As Integer = width - pad * 2
        Dim colGap As Integer = UiHelper.Dpi(16)
        Dim half As Integer = (inner - colGap) \ 2
        Dim fh As Integer = UiHelper.Dpi(FieldHeight96)
        Dim y As Integer = pad + TitleHeight
        Dim i As Integer = 0
        Dim last As Integer = y
        While i < _items.Count
            Dim it As Item = _items(i)
            If it.Buttons IsNot Nothing Then
                Dim visible = it.Buttons.Where(Function(b) b.Visible).ToList()
                If visible.Count > 0 Then
                    If Not measureOnly Then
                        Dim x As Integer = If(it.ButtonsLeft, pad, pad + inner)
                        For Each b In visible
                            Dim rb As RoundedButton = TryCast(b, RoundedButton)
                            Dim bw As Integer = If(rb IsNot Nothing, Math.Max(rb.PreferredWidth(Nothing), TextRenderer.MeasureText(b.Text, b.Font).Width + UiHelper.Dpi(32)),
                                                   b.Width)
                            If it.ButtonsLeft Then
                                b.Bounds = New Rectangle(x, y, bw, fh)
                                x += bw + UiHelper.Dpi(8)
                            Else
                                b.Bounds = New Rectangle(x - bw, y, bw, fh)
                                x -= bw + UiHelper.Dpi(8)
                            End If
                        Next
                    End If
                    y += fh + UiHelper.Dpi(14)
                End If
                last = y
                i += 1
                Continue While
            End If
            If it.Half AndAlso it.Height Is Nothing Then
                Dim pair As Item = If(i + 1 < _items.Count AndAlso _items(i + 1).Half AndAlso _items(i + 1).Height Is Nothing AndAlso _items(i + 1).Buttons Is Nothing, _items(i + 1), Nothing)
                Dim capH As Integer = 0
                For Each p In {it, pair}
                    If p IsNot Nothing AndAlso p.Caption IsNot Nothing Then capH = Math.Max(capH, p.Caption.PreferredHeight + UiHelper.Dpi(5))
                Next
                If Not measureOnly Then
                    Place(it, pad, y, half, capH, fh)
                    If pair IsNot Nothing Then Place(pair, pad + half + colGap, y, inner - half - colGap, capH, fh)
                End If
                y += capH + fh + UiHelper.Dpi(it.Gap)
                i += If(pair Is Nothing, 1, 2)
            Else
                Dim capH As Integer = If(it.Caption Is Nothing, 0, it.Caption.PreferredHeight + UiHelper.Dpi(5))
                Dim h As Integer = If(it.Height Is Nothing, fh, it.Height(inner))
                If Not measureOnly Then Place(it, pad, y, inner, capH, h)
                If h > 0 OrElse capH > 0 Then y += capH + h + UiHelper.Dpi(it.Gap)
                i += 1
            End If
            last = y
        End While
        Return last - UiHelper.Dpi(14) + pad
    End Function

    Private Shared Sub Place(it As Item, x As Integer, y As Integer, w As Integer, capH As Integer, h As Integer)
        If it.Caption IsNot Nothing Then it.Caption.Location = New Point(x, y)
        If it.Side IsNot Nothing Then
            Dim sw As Integer = TextRenderer.MeasureText(it.Side.Text, it.Side.Font).Width + UiHelper.Dpi(56)
            Dim rb As RoundedButton = TryCast(it.Side, RoundedButton)
            If rb IsNot Nothing Then sw = Math.Max(sw, rb.PreferredWidth(Nothing))
            it.Side.Bounds = New Rectangle(x + w - sw, y + capH, sw, h)
            w -= sw + UiHelper.Dpi(8)
        End If
        it.Control.Bounds = New Rectangle(x, y + capH, w, h)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = UiHelper.Dpi(Pad96)
        Const one As TextFormatFlags = TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
        Using b As New SolidBrush(UiTheme.Gold)
            g.FillRectangle(b, pad, pad - UiHelper.Dpi(8), UiHelper.Dpi(28), UiHelper.Dpi(3))
        End Using
        TextRenderer.DrawText(g, _title, UiTheme.FontHeading, New Rectangle(pad - UiHelper.Dpi(1), pad, Width - pad * 2, UiTheme.FontHeading.Height),
                              UiTheme.TextPrimary, one)
        TextRenderer.DrawText(g, _note, UiTheme.FontSmall, New Rectangle(pad, pad + UiTheme.FontHeading.Height + UiHelper.Dpi(4), Width - pad * 2, UiTheme.FontSmall.Height),
                              UiTheme.TextMuted, one)
    End Sub

End Class

''' <summary>
''' Base of the Settings sections: a scrolling page of SettingsCards stacked top to bottom (up to MaxWidth96 wide),
''' the administrator check when it opens, and Run (database work off the UI thread with the refusal / database
''' errors turned into a message). Sections override LoadData.
''' </summary>
Public Class SettingsPanelBase
    Inherits UserControl

    Private Const MaxWidth96 As Integer = 960
    Private Const MinWidth96 As Integer = 620
    Private Const Gap96 As Integer = 16

    Protected ReadOnly pnlPage As New Panel()
    Private _scroller As ContentScroller   ' slim themed bars instead of AutoScroll
    Private ReadOnly _cards As New List(Of SettingsCard)
    Protected ReadOnly tips As New ToolTip()
    Private _busy As Boolean

    ''' <summary>Raised after a save that changed studio_settings (frmMain applies it at once).</summary>
    Public Event SettingsSaved As EventHandler
    ''' <summary>Raised when the section's data has arrived (tests and the render tool wait for it).</summary>
    Public Event DataLoaded As EventHandler

    Public Sub New()
        SuspendLayout()
        AutoScaleMode = AutoScaleMode.None
        BackColor = UiTheme.PageBackground
        Font = UiTheme.FontBody
        DoubleBuffered = True
        _scroller = New ContentScroller(Me)
        pnlPage.BackColor = UiTheme.PageBackground
        UiHelper.SetDoubleBuffered(pnlPage)
        Controls.Add(pnlPage)
        ResumeLayout(False)
    End Sub

    ''' <summary>The logged-in user may use this section (checked when it opens).</summary>
    Public ReadOnly Property IsAllowed As Boolean = Session.IsAdmin

    Public ReadOnly Property Loaded As Boolean
        Get
            Return _loaded
        End Get
    End Property
    Private _loaded As Boolean

    Protected ReadOnly Property IsBusy As Boolean
        Get
            Return _busy
        End Get
    End Property

    Protected Function AddCard(title As String, note As String) As SettingsCard
        Dim c As New SettingsCard(title, note)
        _cards.Add(c)
        pnlPage.Controls.Add(c)
        c.TabIndex = _cards.Count
        Return c
    End Function

    Protected Overrides Sub OnLoad(e As EventArgs)
        MyBase.OnLoad(e)
        If Not IsAllowed Then
            AppLog.Warn($"{If(Session.CurrentUser?.Username, "?")} was refused a Settings section (administrators only).")
            Enabled = False
            Return
        End If
        LoadData()
    End Sub

    ''' <summary>Loads the section's data (override). Call MarkLoaded when it has arrived.</summary>
    Public Overridable Sub LoadData()
        MarkLoaded()
    End Sub

    Protected Sub MarkLoaded()
        _loaded = True
        RelayoutCards()
        RaiseEvent DataLoaded(Me, EventArgs.Empty)
    End Sub

    Protected Sub RaiseSaved()
        RaiseEvent SettingsSaved(Me, EventArgs.Empty)
    End Sub

    Public Sub RelayoutCards()
        PerformLayout()
        pnlPage.Invalidate(True)
    End Sub

    ''' <summary>
    ''' Runs work off the UI thread. Returns Nothing when it worked, otherwise the message to show (refusals as written,
    ''' database errors through Db.FriendlyMessage). quiet = no wait cursor (automatic refreshes).
    ''' </summary>
    Protected Async Function Run(work As Action, Optional quiet As Boolean = False) As Task(Of String)
        If _busy Then Return "Please wait: the previous action is still running."
        _busy = True
        If Not quiet Then UseWaitCursor = True
        Dim failure As String = Nothing
        Try
            Await Task.Run(work)
        Catch ex As ActionRefusedException
            failure = ex.Message
        Catch ex As MySqlException
            AppLog.Error("Settings: database error.", ex)
            failure = Db.FriendlyMessage(ex)
        Catch ex As Exception When TypeOf ex Is IO.IOException OrElse TypeOf ex Is UnauthorizedAccessException
            AppLog.Error("Settings: file error.", ex)
            failure = ex.Message
        Finally
            _busy = False
            If Not IsDisposed AndAlso Not quiet Then UseWaitCursor = False
        End Try
        Return failure
    End Function

    ''' <summary>Shows a message in a card's notice (and relays out).</summary>
    Protected Sub Notify(notice As NoticeBar, kind As MessageKind, message As String)
        notice.ShowMessage(kind, message)
        notice.Visible = True
        RelayoutCards()
    End Sub

    Protected Sub HideNotice(notice As NoticeBar)
        If Not notice.Visible Then Return
        notice.HideMessage()
        notice.Visible = False
        RelayoutCards()
    End Sub

    Protected Shared Function NewButton(text As String, style As RoundedButtonStyle, Optional glyph As String = Nothing) As RoundedButton
        Return New RoundedButton With {.Text = text, .ButtonStyle = style, .IconGlyph = glyph}
    End Function

    Protected Shared Function NewBox(placeholder As String, maxLength As Integer) As RoundedTextBox
        Return New RoundedTextBox With {.PlaceholderText = placeholder, .MaxLength = maxLength}
    End Function

    Protected Shared Function NewDropDown(items As String()) As RoundedDropDown
        Return New RoundedDropDown With {.Items = items, .SelectedIndex = If(items.Length > 0, 0, -1)}
    End Function

    Protected Shared Sub SetupGrid(g As ThemedGrid, empty As String)
        g.EmptyText = empty
        g.BackgroundColor = UiTheme.White
    End Sub

    ''' <summary>Header + up to maxRows rows (at least 2), so the card doesn't need its own scrolling for short lists.</summary>
    Protected Shared Function GridHeight(g As ThemedGrid, maxRows As Integer) As Integer
        Dim rows As Integer = Math.Max(2, Math.Min(maxRows, g.Rows.Count))
        Return g.ColumnHeadersHeight + g.RowTemplate.Height * rows + UiHelper.Dpi(2)
    End Function

    ''' <summary>Draws a grid's "status" column as a pill (Active / Inactive, Open / Closed).</summary>
    Protected Shared Sub PaintStatusPill(sender As Object, e As DataGridViewCellPaintingEventArgs)
        Dim g As ThemedGrid = DirectCast(sender, ThemedGrid)
        If e.RowIndex < 0 OrElse g.Columns(e.ColumnIndex).Name <> "status" Then Return
        Dim text As String = Convert.ToString(e.Value)
        Dim colors As Tuple(Of Color, Color)
        Select Case text
            Case "Active", "Open" : colors = Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case "Closed" : colors = Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case Else : colors = Tuple.Create(UiTheme.PageBackground, UiTheme.TextMuted)
        End Select
        ThemedGrid.PaintPillCell(e, text, colors.Item1, colors.Item2)
        e.Handled = True
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        If pnlPage Is Nothing OrElse _cards Is Nothing Then
            MyBase.OnLayout(e)
            Return
        End If
        Dim before As Size = ClientSize
        LayoutPage()
        MyBase.OnLayout(e)
        If ClientSize <> before Then
            LayoutPage()
            MyBase.OnLayout(e)
        End If
    End Sub

    Private Sub LayoutPage()
        Dim pad As Integer = UiHelper.Dpi(4)
        Dim w As Integer = Math.Max(ClientSize.Width, UiHelper.Dpi(MinWidth96))
        Dim needed As Integer = Stack(w, measureOnly:=True)
        pnlPage.Bounds = New Rectangle(0, 0, w, Math.Max(ClientSize.Height, needed))
        _scroller?.ContentArranged(pnlPage.Size)
        Stack(w, measureOnly:=False)
    End Sub

    Private Function Stack(w As Integer, measureOnly As Boolean) As Integer
        Dim cw As Integer = Math.Min(w - UiHelper.Dpi(8), UiHelper.Dpi(MaxWidth96))
        Dim y As Integer = 0
        For Each c In _cards
            If Not c.Visible Then Continue For
            Dim h As Integer = c.Arrange(cw, measureOnly)
            If Not measureOnly Then c.Bounds = New Rectangle(0, y, cw, h)
            y += h + UiHelper.Dpi(Gap96)
        Next
        Return y + UiHelper.Dpi(8)
    End Function

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then tips.Dispose()
        MyBase.Dispose(disposing)
    End Sub

End Class
