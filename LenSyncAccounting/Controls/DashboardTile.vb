Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' White rounded dashboard tile with a title (and optional muted note on the right) painted at the top.
''' Its Padding keeps docked children below the title.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class DashboardTile
    Inherits RoundedPanel

    Private _title As String = ""
    Private _note As String = ""

    Public Sub New()
        SetStyle(ControlStyles.ResizeRedraw, True)
        UpdatePadding()
    End Sub

    <Category("Appearance"), DefaultValue("")>
    Public Property Title As String
        Get
            Return _title
        End Get
        Set(value As String)
            _title = If(value, "")
            Invalidate()
        End Set
    End Property

    ''' <summary>Small muted text at the top right ("last 6 months", "All open items").</summary>
    <Category("Appearance"), DefaultValue("")>
    Public Property Note As String
        Get
            Return _note
        End Get
        Set(value As String)
            _note = If(value, "")
            Invalidate()
        End Set
    End Property

    Private Sub UpdatePadding()
        Dim pad As Integer = UiHelper.Dpi(18)
        Padding = New Padding(pad, pad + UiTheme.FontTileTitle.Height + UiHelper.Dpi(10), pad, UiHelper.Dpi(12))
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim pad As Integer = UiHelper.Dpi(18)
        Dim titleH As Integer = UiTheme.FontTileTitle.Height
        Dim noteW As Integer = If(_note.Length > 0, TextRenderer.MeasureText(_note, UiTheme.FontSmall).Width, 0)
        TextRenderer.DrawText(e.Graphics, _title, UiTheme.FontTileTitle,
                              New Rectangle(pad, pad, Math.Max(0, Width - pad * 2 - noteW - UiHelper.Dpi(8)), titleH),
                              UiTheme.TextPrimary, TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine Or
                                                   TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
        If noteW > 0 Then
            TextRenderer.DrawText(e.Graphics, _note, UiTheme.FontSmall, New Rectangle(Width - pad - noteW, pad, noteW, titleH),
                                  UiTheme.TextMuted, TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine Or
                                                     TextFormatFlags.VerticalCenter Or TextFormatFlags.Right)
        End If
    End Sub

End Class

''' <summary>
''' Small KPI tile: icon chip + title, a ₱ amount, and a detail line (a % change in green / red, or a count).
''' Amount and detail form one block, centered under the title. A change can be drawn as a soft pill,
''' and the note after it can be colored (red for "overdue").
''' Highlight = light gold tile (Receivables). Raises Click when clicked or activated with Enter / Space.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class KpiTile
    Inherits RoundedPanel

    Private _title As String = ""
    Private _glyph As String = ""
    Private _amount As String = "—"
    Private _detail As String = ""
    Private _detailColor As Color = UiTheme.TextMuted
    Private _note As String = ""
    Private _asPill As Boolean
    Private _noteColor As Color?
    Private _highlight As Boolean
    Private _hover As Boolean

    Public Sub New()
        SetStyle(ControlStyles.Selectable, True)
        TabStop = True
        Cursor = Cursors.Hand
        AccessibleRole = AccessibleRole.PushButton
    End Sub

    Public Sub SetContent(title As String, glyph As String)
        _title = title
        _glyph = glyph
        AccessibleName = title
        Invalidate()
    End Sub

    ''' <summary>
    ''' Amount text, detail line and its color, and a muted note after the detail.
    ''' asPill draws the detail as a soft colored pill (use for % changes); noteColor overrides the note color
    ''' (e.g. red for overdue amounts).
    ''' </summary>
    Public Sub SetValues(amount As String, detail As String, detailColor As Color, Optional note As String = "",
                         Optional asPill As Boolean = False, Optional noteColor As Color? = Nothing)
        _amount = If(amount, "")
        _detail = If(detail, "")
        _detailColor = detailColor
        _note = If(note, "")
        _asPill = asPill
        _noteColor = noteColor
        AccessibleDescription = $"{_amount}. {_detail} {_note}".Trim()
        Invalidate()
    End Sub

    <Category("Appearance"), DefaultValue(False)>
    Public Property Highlight As Boolean
        Get
            Return _highlight
        End Get
        Set(value As Boolean)
            _highlight = value
            BackColor = If(value, UiTheme.LightGold, UiTheme.White)
            BorderColor = If(value, UiTheme.LightGoldBorder, UiTheme.CardBorder)
        End Set
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        Dim g As Graphics = e.Graphics
        g.SmoothingMode = SmoothingMode.AntiAlias
        Dim pad As Integer = UiHelper.Dpi(16)
        Dim w As Integer = Width - pad * 2

        ' Icon chip + title
        Dim chip As Integer = UiHelper.Dpi(28)
        Dim chipRect As New Rectangle(pad, pad, chip, chip)
        ' Narrow tiles (seven in a row on the Expenses screen at 1366 px) leave the chip out so the title fits.
        Dim showChip As Boolean = UiHelper.TextWidth(g, _title, UiTheme.FontLabel) <= Width - pad * 2 - chip - UiHelper.Dpi(8)
        Dim titleLeft As Integer = pad
        If showChip Then
            Using b As New SolidBrush(If(_highlight, UiTheme.White, UiTheme.PageBackground))
                g.FillEllipse(b, chipRect)
            End Using
            Icons.Draw(g, _glyph, UiTheme.FontIconSmall, If(_highlight, UiTheme.DarkGold, UiTheme.Navy), chipRect)
            titleLeft = chipRect.Right + UiHelper.Dpi(8)
        End If
        TextRenderer.DrawText(g, _title, UiTheme.FontLabel, New Rectangle(titleLeft, pad, Math.Max(0, Width - pad - titleLeft), chip),
                              If(_highlight, UiTheme.DarkGold, UiTheme.TextMuted),
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)

        ' Amount + detail line form one block, centered in the space under the title (no empty gap).
        Dim amountFont As Font = UiTheme.FontAmountTile
        If UiHelper.TextWidth(g, _amount, amountFont) > w Then amountFont = UiTheme.FontAmountTileSmall
        Dim amountH As Integer = amountFont.Height
        Dim lineH As Integer = UiTheme.FontLabel.Height
        Dim gapY As Integer = UiHelper.Dpi(8)
        Dim hasLine As Boolean = _detail.Length > 0 OrElse _note.Length > 0
        Dim blockH As Integer = amountH + If(hasLine, gapY + lineH, 0)
        Dim areaTop As Integer = chipRect.Bottom
        Dim areaH As Integer = Height - UiHelper.Dpi(12) - areaTop
        Dim blockTop As Integer = Math.Max(areaTop + UiHelper.Dpi(2), areaTop + (areaH - blockH) \ 2)

        TextRenderer.DrawText(g, _amount, amountFont, New Rectangle(pad - UiHelper.Dpi(1), blockTop, w, amountH), UiTheme.TextPrimary,
                              TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding)

        If hasLine Then
            Dim lineTop As Integer = blockTop + amountH + gapY
            Dim x As Integer = pad
            Dim flags As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter

            If _detail.Length > 0 Then
                Dim dw As Integer = UiHelper.TextWidth(g, _detail, UiTheme.FontLabel)
                If _asPill Then
                    Dim ph As Integer = lineH + UiHelper.Dpi(4)
                    Dim pw As Integer = dw + UiHelper.Dpi(16)
                    Dim pillRect As New Rectangle(x, lineTop - UiHelper.Dpi(2), pw, ph)
                    Using path = UiHelper.RoundedRect(pillRect, ph / 2.0F)
                        Using b As New SolidBrush(UiHelper.Blend(_detailColor, If(_highlight, UiTheme.LightGold, UiTheme.White), 0.88F))
                            g.FillPath(b, path)
                        End Using
                    End Using
                    TextRenderer.DrawText(g, _detail, UiTheme.FontLabel, pillRect, _detailColor, flags Or TextFormatFlags.HorizontalCenter)
                    x += pw + UiHelper.Dpi(8)
                Else
                    TextRenderer.DrawText(g, _detail, UiTheme.FontLabel, New Rectangle(x, lineTop, dw + UiHelper.Dpi(2), lineH), _detailColor, flags)
                    x += dw + UiHelper.Dpi(8)
                End If
            End If

            If _note.Length > 0 Then
                Dim noteFont As Font = If(_noteColor.HasValue, UiTheme.FontLabel, UiTheme.FontSmall)
                Dim noteColor As Color = If(_noteColor.HasValue, _noteColor.Value, If(_highlight, UiTheme.DarkGold, UiTheme.TextMuted))
                TextRenderer.DrawText(g, _note, noteFont, New Rectangle(x, lineTop, Math.Max(0, Width - pad - x), lineH),
                                      noteColor, flags Or TextFormatFlags.EndEllipsis)
            End If
        End If

        ' Hover / keyboard focus outline.
        If _hover OrElse (Focused AndAlso ShowFocusCues) Then
            Using path = UiHelper.RoundedRect(New RectangleF(0.5F, 0.5F, Width - 2.0F, Height - 2.0F), UiHelper.Dpi(CSng(Radius)))
                Using p As New Pen(If(_highlight, UiTheme.Gold, UiTheme.SecondaryBlue), Math.Max(1.0F, UiHelper.Dpi(1.5F)))
                    g.DrawPath(p, path)
                End Using
            End Using
        End If
    End Sub

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        MyBase.OnMouseEnter(e)
        _hover = True
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        _hover = False
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        MyBase.OnMouseDown(e)
        Focus()
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space Then
            e.Handled = True
            OnClick(EventArgs.Empty)
        End If
    End Sub

End Class