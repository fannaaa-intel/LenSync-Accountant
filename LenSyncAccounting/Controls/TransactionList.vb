Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Recent transactions: arrow icon (green in / red out), name, "ref · customer or supplier · date",
''' and the signed amount in green / red. Pending rows get a small "Pending" or "Rejected" tag
''' (they are not in any total until approved). Shows as many rows as fit.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class TransactionList
    Inherits Control

    Private _rows As New List(Of RecentTransaction)
    Private _emptyText As String = "No transactions."

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw, True)
        UpdateStyles()
        BackColor = UiTheme.White
        AccessibleRole = AccessibleRole.List
    End Sub

    Public Sub SetRows(rows As IEnumerable(Of RecentTransaction), emptyText As String)
        _rows = If(rows, Enumerable.Empty(Of RecentTransaction)).ToList()
        _emptyText = emptyText
        AccessibleDescription = If(_rows.Count = 0, emptyText,
            String.Join("; ", _rows.Select(Function(r) $"{r.TransactionNo} {r.Name} {Formatters.SignedPeso(r.SignedAmount)}")))
        Invalidate()
    End Sub

    Private ReadOnly Property RowHeight As Integer
        Get
            Return UiHelper.Dpi(46)
        End Get
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g As Graphics = e.Graphics
        g.Clear(BackColor)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Const one As TextFormatFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis

        If _rows.Count = 0 Then
            TextRenderer.DrawText(g, _emptyText, UiTheme.FontSmall, ClientRectangle, UiTheme.TextMuted,
                                  TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
            Return
        End If

        Dim rowH As Integer = RowHeight
        Dim chip As Integer = UiHelper.Dpi(30)
        Dim y As Integer = 0
        For i As Integer = 0 To _rows.Count - 1
            If y + rowH > Height Then Exit For
            Dim row As RecentTransaction = _rows(i)
            Dim accent As Color = If(row.IsRevenue, UiTheme.Success, UiTheme.Danger)

            Dim chipRect As New Rectangle(0, y + (rowH - chip) \ 2, chip, chip)
            Using b As New SolidBrush(If(row.IsRevenue, UiTheme.SuccessSoft, UiTheme.DangerSoft))
                g.FillEllipse(b, chipRect)
            End Using
            Icons.Draw(g, If(row.IsRevenue, Icons.ArrowIn, Icons.ArrowOut), UiTheme.FontIconSmall, accent, chipRect)

            Dim amountText As String = Formatters.SignedPeso(row.SignedAmount)
            Dim amountW As Integer = UiHelper.TextWidth(g, amountText, UiTheme.FontBodyBold)
            Dim textLeft As Integer = chipRect.Right + UiHelper.Dpi(12)
            Dim textW As Integer = Math.Max(0, Width - textLeft - amountW - UiHelper.Dpi(12))
            Dim nameH As Integer = UiTheme.FontLabel.Height
            Dim subH As Integer = UiTheme.FontSmall.Height
            Dim textTop As Integer = y + (rowH - nameH - subH - UiHelper.Dpi(2)) \ 2

            TextRenderer.DrawText(g, row.Name, UiTheme.FontLabel, New Rectangle(textLeft, textTop, textW, nameH), UiTheme.TextPrimary, one)
            Dim parts As New List(Of String) From {row.TransactionNo}
            If row.Party.Length > 0 Then parts.Add(row.Party)
            parts.Add(Formatters.ShortDate(row.TransactionDate))
            TextRenderer.DrawText(g, String.Join("  ·  ", parts), UiTheme.FontSmall,
                                  New Rectangle(textLeft, textTop + nameH + UiHelper.Dpi(2), textW, subH), UiTheme.TextMuted, one)

            If row.IsVerified Then
                TextRenderer.DrawText(g, amountText, UiTheme.FontBodyBold, New Rectangle(Width - amountW, y, amountW, rowH), accent,
                                      one Or TextFormatFlags.VerticalCenter)
            Else
                TextRenderer.DrawText(g, amountText, UiTheme.FontBodyBold, New Rectangle(Width - amountW, textTop, amountW, nameH), accent, one)
                Dim tag As String = RevenueRules.ApprovalText(row.IsVerified, row.IsRejected)
                Dim tagW As Integer = UiHelper.TextWidth(g, tag, UiTheme.FontSmall)
                TextRenderer.DrawText(g, tag, UiTheme.FontSmall, New Rectangle(Width - tagW, textTop + nameH + UiHelper.Dpi(2), tagW, subH),
                                      If(row.IsRejected, UiTheme.Danger, UiTheme.DarkGold), one)
            End If

            If i < _rows.Count - 1 AndAlso y + rowH * 2 <= Height Then
                Using p As New Pen(UiTheme.TrackOnWhite, 1.0F)
                    g.DrawLine(p, textLeft, y + rowH - 1, Width, y + rowH - 1)
                End Using
            End If
            y += rowH
        Next
    End Sub

End Class
