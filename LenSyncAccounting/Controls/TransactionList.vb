Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Recent transactions: arrow icon (green in / red out), name, "ref · customer or supplier · date",
''' and the signed amount in green / red. Pending rows get a small "Pending" or "Rejected" tag
''' (they are not in any total until approved); ShowStatus tags the approved ones too. Hovering a rejected row shows the
''' reason. RowActivated: a row was clicked, or Enter pressed on it (Up / Down move). Shows as many rows as fit.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class TransactionList
    Inherits Control

    Private _rows As New List(Of RecentTransaction)
    Private _emptyText As String = "No transactions."
    Private _current As Integer = -1      ' under the mouse, or chosen with the keyboard
    Private _tipRow As Integer = -1
    Private ReadOnly _tip As New ToolTip()

    Public Event RowActivated(row As RecentTransaction)

    ''' <summary>Tag every row with its status, not only the ones that don't count yet.</summary>
    <Category("Appearance"), DefaultValue(False)>
    Public Property ShowStatus As Boolean

    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or
                 ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        UpdateStyles()
        TabStop = True
        BackColor = UiTheme.White
        AccessibleRole = AccessibleRole.List
    End Sub

    Public Sub SetRows(rows As IEnumerable(Of RecentTransaction), emptyText As String)
        _rows = If(rows, Enumerable.Empty(Of RecentTransaction)).ToList()
        _emptyText = emptyText
        _current = -1
        _tipRow = -1
        _tip.SetToolTip(Me, Nothing)
        Cursor = Cursors.Default
        AccessibleDescription = If(_rows.Count = 0, emptyText,
            String.Join("; ", _rows.Select(Function(r) $"{r.TransactionNo} {r.Name} {Formatters.SignedPeso(r.SignedAmount)} {r.StatusText}")))
        Invalidate()
    End Sub

    Private ReadOnly Property RowHeight As Integer
        Get
            Return UiHelper.Dpi(46)
        End Get
    End Property

    ''' <summary>What the hover tip says about a row: its status and, when rejected, why.</summary>
    Public Shared Function TipText(row As RecentTransaction) As String
        Return $"{row.TransactionNo}  ·  {row.StatusText}" & If(row.IsRejected, ": " & row.RejectionReason, "") & vbLf & "Click to open the record"
    End Function

    ''' <summary>Rows that fit and are drawn.</summary>
    Public ReadOnly Property ShownCount As Integer
        Get
            Return Math.Min(_rows.Count, Height \ RowHeight)
        End Get
    End Property

    Private Function RowAt(y As Integer) As Integer
        Dim i As Integer = y \ RowHeight
        Return If(y >= 0 AndAlso i < ShownCount, i, -1)
    End Function

    Private Sub SetCurrent(index As Integer)
        If index = _current Then Return
        _current = index
        Invalidate()
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        MyBase.OnMouseMove(e)
        Dim i As Integer = RowAt(e.Y)
        SetCurrent(i)
        Cursor = If(i >= 0, Cursors.Hand, Cursors.Default)
        If i <> _tipRow Then
            _tipRow = i
            _tip.SetToolTip(Me, If(i >= 0, TipText(_rows(i)), Nothing))
        End If
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        MyBase.OnMouseLeave(e)
        If Not Focused Then SetCurrent(-1)
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
        Dim i As Integer = RowAt(e.Y)
        If e.Button = MouseButtons.Left AndAlso i >= 0 Then RaiseEvent RowActivated(_rows(i))
    End Sub

    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Up OrElse keyData = Keys.Down OrElse MyBase.IsInputKey(keyData)
    End Function

    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        Select Case e.KeyCode
            Case Keys.Up : SetCurrent(Math.Max(0, _current - 1))
            Case Keys.Down : SetCurrent(Math.Min(ShownCount - 1, _current + 1))
            Case Keys.Enter, Keys.Space
                If _current >= 0 AndAlso _current < ShownCount Then RaiseEvent RowActivated(_rows(_current))
            Case Else : Return
        End Select
        e.Handled = True
    End Sub

    Protected Overrides Sub OnGotFocus(e As EventArgs)
        MyBase.OnGotFocus(e)
        If _current < 0 AndAlso ShownCount > 0 Then SetCurrent(0)
    End Sub

    Protected Overrides Sub OnLostFocus(e As EventArgs)
        MyBase.OnLostFocus(e)
        SetCurrent(-1)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then _tip.Dispose()
        MyBase.Dispose(disposing)
    End Sub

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
            If i = _current Then
                Using path = UiHelper.RoundedRect(New RectangleF(0, y, Width - 1.0F, rowH - 1.0F), UiHelper.Dpi(CSng(UiTheme.RadiusInput)))
                    Using b As New SolidBrush(UiTheme.RowHover)
                        g.FillPath(b, path)
                    End Using
                End Using
            End If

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

            If row.IsVerified AndAlso Not row.IsDuplicate AndAlso Not ShowStatus Then
                TextRenderer.DrawText(g, amountText, UiTheme.FontBodyBold, New Rectangle(Width - amountW, y, amountW, rowH), accent,
                                      one Or TextFormatFlags.VerticalCenter)
            Else
                TextRenderer.DrawText(g, amountText, UiTheme.FontBodyBold, New Rectangle(Width - amountW, textTop, amountW, nameH), accent, one)
                Dim tag As String = row.StatusText
                Dim tagW As Integer = UiHelper.TextWidth(g, tag, UiTheme.FontSmall)
                ' Status as a soft pill: green approved, light gold pending, red rejected.
                Dim approved As Boolean = row.IsVerified AndAlso Not row.IsDuplicate
                Dim pill As New Rectangle(Width - tagW - UiHelper.Dpi(16), textTop + nameH + UiHelper.Dpi(1), tagW + UiHelper.Dpi(16), subH + UiHelper.Dpi(3))
                ThemedGrid.DrawPill(g, pill, tag, UiTheme.FontSmall,
                                    If(row.IsRejected, UiTheme.DangerSoft, If(approved, UiTheme.SuccessSoft, UiTheme.LightGold)),
                                    If(row.IsRejected, UiTheme.Danger, If(approved, UiTheme.Success, UiTheme.DarkGold)))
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
