Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' A clickable row for "Needs attention" and the staff notifications: icon chip, title, muted detail, and on the
''' right either a count badge or a chevron. A real Button (Tab / Enter / Space).
''' Tone: Normal = navy chip; Warning = light gold chip with dark gold icon; Danger = soft red chip (overdue);
''' Success = soft green chip (approved); Done = muted (count 0).
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class ActionRow
    Inherits Button

    Public Enum RowTone
        Normal
        Warning
        Danger
        Success
        Done
    End Enum

    Private _glyph As String = ""
    Private _detail As String = ""
    Private _badge As String = ""
    Private _tone As RowTone = RowTone.Normal
    Private _hover As Boolean
    Private Shared ReadOnly Tip As New ToolTip()

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or
                 ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        UpdateStyles()
        FlatStyle = FlatStyle.Flat
        FlatAppearance.BorderSize = 0
        BackColor = UiTheme.White
        Cursor = Cursors.Hand
        UseVisualStyleBackColor = False
        Font = UiTheme.FontLabel
    End Sub

    Public Sub SetContent(title As String, glyph As String, detail As String,
                          Optional badge As String = "", Optional tone As RowTone = RowTone.Normal)
        Text = title
        _glyph = glyph
        _detail = If(detail, "")
        _badge = If(badge, "")
        _tone = tone
        AccessibleName = title
        AccessibleDescription = $"{_badge} {_detail}".Trim()
        Tip.SetToolTip(Me, If(_detail.Length > 0, $"{title}: {_detail}", title))
        Invalidate()
    End Sub

    Protected Overrides Sub OnPaint(pevent As PaintEventArgs)
        Dim g As Graphics = pevent.Graphics
        g.Clear(UiHelper.EffectiveBackColor(Parent))
        g.SmoothingMode = SmoothingMode.AntiAlias
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis

        If _hover OrElse (Focused AndAlso ShowFocusCues) Then
            Using path = UiHelper.RoundedRect(New RectangleF(0, 0, Width - 1.0F, Height - 1.0F), UiHelper.Dpi(CSng(UiTheme.RadiusInput)))
                Using b As New SolidBrush(UiTheme.RowHover)
                    g.FillPath(b, path)
                End Using
                If Focused AndAlso ShowFocusCues Then
                    Using p As New Pen(UiTheme.SecondaryBlue, 1.0F)
                        g.DrawPath(p, path)
                    End Using
                End If
            End Using
        End If

        Dim padX As Integer = UiHelper.Dpi(8)
        Dim chip As Integer = Math.Min(UiHelper.Dpi(30), Height - UiHelper.Dpi(8))
        Dim chipRect As New Rectangle(padX, (Height - chip) \ 2, chip, chip)
        Dim chipFill As Color = UiTheme.Navy, iconColor As Color = UiTheme.Gold
        Select Case _tone
            Case RowTone.Warning : chipFill = UiTheme.LightGold : iconColor = UiTheme.DarkGold
            Case RowTone.Danger : chipFill = UiTheme.DangerSoft : iconColor = UiTheme.Danger
            Case RowTone.Success : chipFill = UiTheme.SuccessSoft : iconColor = UiTheme.Success
            Case RowTone.Done : chipFill = UiTheme.PageBackground : iconColor = UiTheme.TextMuted
        End Select
        Using path = UiHelper.RoundedRect(chipRect, UiHelper.Dpi(8.0F))
            Using b As New SolidBrush(chipFill)
                g.FillPath(b, path)
            End Using
        End Using
        Icons.Draw(g, _glyph, UiTheme.FontIconSmall, iconColor, chipRect)

        ' Right side: badge (count) or chevron.
        Dim rightW As Integer
        If _badge.Length > 0 Then
            Dim bw As Integer = UiHelper.TextWidth(g, _badge, UiTheme.FontLabel) + UiHelper.Dpi(14)
            Dim bh As Integer = UiTheme.FontLabel.Height + UiHelper.Dpi(4)
            Dim badgeRect As New Rectangle(Width - padX - bw, (Height - bh) \ 2, bw, bh)
            Dim badgeFill As Color = UiTheme.Navy, badgeText As Color = UiTheme.TextOnNavy
            Select Case _tone
                Case RowTone.Warning : badgeFill = UiTheme.Gold : badgeText = UiTheme.Navy
                Case RowTone.Danger : badgeFill = UiTheme.Danger : badgeText = UiTheme.White
                Case RowTone.Done : badgeFill = UiTheme.PageBackground : badgeText = UiTheme.TextMuted
            End Select
            Using path = UiHelper.RoundedRect(badgeRect, bh / 2.0F)
                Using b As New SolidBrush(badgeFill)
                    g.FillPath(b, path)
                End Using
            End Using
            TextRenderer.DrawText(g, _badge, UiTheme.FontLabel, badgeRect, badgeText, one Or TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            rightW = bw + padX * 2
        Else
            Dim cw As Integer = UiHelper.Dpi(16)
            Icons.Draw(g, Icons.ChevronRight, UiTheme.FontIconSmall, UiTheme.TextMuted, New Rectangle(Width - padX - cw, 0, cw, Height))
            rightW = cw + padX * 2
        End If

        Dim textLeft As Integer = chipRect.Right + UiHelper.Dpi(10)
        Dim textW As Integer = Math.Max(0, Width - textLeft - rightW)
        Dim titleH As Integer = Font.Height
        Dim detailH As Integer = If(_detail.Length > 0, UiTheme.FontSmall.Height, 0)
        Dim top As Integer = (Height - titleH - detailH) \ 2
        TextRenderer.DrawText(g, Text, Font, New Rectangle(textLeft, top, textW, titleH),
                              If(_tone = RowTone.Done, UiTheme.TextMuted, UiTheme.TextPrimary), one)
        If detailH > 0 Then
            TextRenderer.DrawText(g, _detail, UiTheme.FontSmall, New Rectangle(textLeft, top + titleH, textW, detailH), UiTheme.TextMuted, one)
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

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        Invalidate()
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        Invalidate()
    End Sub

End Class