Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Read-only record grid in the app theme: light header strip, horizontal row lines only, full-row select,
''' no row headers, double-buffered. Columns fill the width by weight. DrawPill paints status badges
''' (Paid / Unpaid / Verified...) in CellPainting handlers.
''' </summary>
<ToolboxItem(True), DesignerCategory("Code")>
Public Class ThemedGrid
    Inherits DataGridView

    Public Sub New()
        DoubleBuffered = True
        BorderStyle = BorderStyle.None
        BackgroundColor = UiTheme.White
        GridColor = UiTheme.CardBorder
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None
        EnableHeadersVisualStyles = False
        RowHeadersVisible = False
        AllowUserToAddRows = False
        AllowUserToDeleteRows = False
        AllowUserToResizeRows = False
        AllowUserToOrderColumns = False
        Me.ReadOnly = True
        SelectionMode = DataGridViewSelectionMode.FullRowSelect
        MultiSelect = False
        AutoGenerateColumns = False
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        ' Roomy rows: text never touches the row lines (same height on every screen).
        ColumnHeadersHeight = UiHelper.Dpi(44)
        RowTemplate.Height = UiHelper.Dpi(44)
        StandardTab = True
        Font = UiTheme.FontBody

        Dim cellPad As New Padding(UiHelper.Dpi(8), 0, UiHelper.Dpi(8), 0)
        With ColumnHeadersDefaultCellStyle
            .BackColor = UiTheme.GridHeader
            .ForeColor = UiTheme.TextMuted
            .SelectionBackColor = UiTheme.GridHeader
            .SelectionForeColor = UiTheme.TextMuted
            .Font = UiTheme.FontLabel
            .Padding = cellPad
            .WrapMode = DataGridViewTriState.False
            .Alignment = DataGridViewContentAlignment.MiddleLeft
        End With
        With DefaultCellStyle
            .BackColor = UiTheme.White
            .ForeColor = UiTheme.TextPrimary
            .SelectionBackColor = UiTheme.GridSelection
            .SelectionForeColor = UiTheme.TextPrimary
            .Font = UiTheme.FontBody
            .Padding = cellPad
            .WrapMode = DataGridViewTriState.False
            .FormatProvider = Formatters.Culture
        End With
    End Sub

    Private _emptyText As String = ""

    ''' <summary>Muted message centred under the header while the grid has no rows ("" = none).</summary>
    <Category("Appearance"), DefaultValue("")>
    Public Property EmptyText As String
        Get
            Return _emptyText
        End Get
        Set(value As String)
            value = If(value, "")
            If value = _emptyText Then Return
            _emptyText = value
            Invalidate()
        End Set
    End Property

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        MyBase.OnPaint(e)
        If Rows.Count > 0 OrElse _emptyText.Length = 0 Then Return
        Dim top As Integer = If(ColumnHeadersVisible, ColumnHeadersHeight, 0)
        Dim area As New Rectangle(UiHelper.Dpi(16), top, Math.Max(0, ClientSize.Width - UiHelper.Dpi(32)),
                                  Math.Max(0, ClientSize.Height - top))
        TextRenderer.DrawText(e.Graphics, _emptyText, UiTheme.FontBody, area, UiTheme.TextMuted,
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or
                              TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
    End Sub

    Protected Overrides Sub OnRowsAdded(e As DataGridViewRowsAddedEventArgs)
        MyBase.OnRowsAdded(e)
        If _emptyText.Length > 0 Then Invalidate()
    End Sub

    Protected Overrides Sub OnRowsRemoved(e As DataGridViewRowsRemovedEventArgs)
        MyBase.OnRowsRemoved(e)
        If _emptyText.Length > 0 Then Invalidate()
    End Sub

    ''' <summary>Adds a text column. weight = share of the width; minWidth96 in logical pixels.</summary>
    Public Function AddColumn(name As String, header As String, weight As Single, minWidth96 As Integer,
                              Optional valueType As Type = Nothing, Optional format As String = Nothing,
                              Optional rightAlign As Boolean = False) As DataGridViewTextBoxColumn
        Dim c As New DataGridViewTextBoxColumn With {
            .Name = name, .HeaderText = header, .FillWeight = weight, .MinimumWidth = UiHelper.Dpi(minWidth96),
            .SortMode = DataGridViewColumnSortMode.Automatic, .ValueType = If(valueType, GetType(String))}
        If format IsNot Nothing Then c.DefaultCellStyle.Format = format
        If rightAlign Then
            c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight
            c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight
        End If
        Columns.Add(c)
        Return c
    End Function

    ''' <summary>
    ''' Paints a cell as a rounded badge (soft fill, colored text), keeping the row's background and
    ''' selection. Call from CellPainting, then set e.Handled = True.
    ''' </summary>
    Public Shared Sub PaintPillCell(e As DataGridViewCellPaintingEventArgs, text As String, back As Color, fore As Color)
        e.PaintBackground(e.CellBounds, (e.State And DataGridViewElementStates.Selected) <> 0)
        If String.IsNullOrEmpty(text) Then Return
        Dim g As Graphics = e.Graphics
        Dim pad As Integer = UiHelper.Dpi(8)
        Dim h As Integer = UiHelper.Dpi(22)
        Dim w As Integer = Math.Min(e.CellBounds.Width - pad * 2, UiHelper.TextWidth(g, text, UiTheme.FontSmall) + UiHelper.Dpi(18))
        If w <= 0 Then Return
        Dim r As New Rectangle(e.CellBounds.X + pad, e.CellBounds.Y + (e.CellBounds.Height - h) \ 2, w, h)
        DrawPill(g, r, text, UiTheme.FontSmall, back, fore)
    End Sub

    ''' <summary>Rounded badge with centered text (also used outside grids).</summary>
    Public Shared Sub DrawPill(g As Graphics, r As Rectangle, text As String, font As Font, back As Color, fore As Color)
        Dim oldMode As SmoothingMode = g.SmoothingMode
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using path = UiHelper.RoundedRect(New RectangleF(r.X, r.Y, r.Width - 1, r.Height - 1), r.Height / 2.0F)
            Using b As New SolidBrush(back)
                g.FillPath(b, path)
            End Using
        End Using
        g.SmoothingMode = oldMode
        TextRenderer.DrawText(g, text, font, r, fore,
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or
                              TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding)
    End Sub

    ''' <summary>Badge colors for payment and review states (one place, so every screen matches).</summary>
    Public Shared Function PillColors(text As String) As Tuple(Of Color, Color)
        Select Case text
            Case "Paid", RevenueRules.TextVerified, JournalRules.StatusPosted
                Return Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case "Partially Paid", RevenueRules.TextUnverified, JournalRules.StatusDraft
                Return Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case JournalRules.TextReversed, JournalRules.TypeReversal
                Return Tuple.Create(UiTheme.InfoSoft, UiTheme.SecondaryBlue)
            Case "Unpaid", RevenueRules.TextDuplicate
                Return Tuple.Create(UiTheme.DangerSoft, UiTheme.Danger)
            Case Else
                Return Tuple.Create(UiTheme.PageBackground, UiTheme.TextMuted)
        End Select
    End Function

End Class
