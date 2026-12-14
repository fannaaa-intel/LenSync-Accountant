Imports System.ComponentModel
Imports System.Drawing.Drawing2D

''' <summary>
''' Read-only record grid in the app theme: light header strip, horizontal row lines only, full-row select,
''' no row headers, double-buffered. Columns fill the width by weight. DrawPill paints status badges
''' (Paid / Unpaid / Approved...) in CellPainting handlers.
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

        ' Slim themed bars painted over the rows' right / bottom edge instead of the wide Windows bars.
        ScrollBars = ScrollBars.None
        _vBar = New ScrollBarModel(Me, True)
        _hBar = New ScrollBarModel(Me, False)
        AddHandler _vBar.Scrolled, Sub(s, e) ScrollToVisibleRow(_vBar.Value)
        AddHandler _hBar.Scrolled, Sub(s, e) SetHorizontalOffset(_hBar.Value)
    End Sub

#Region "Scroll bars"

    Private ReadOnly _vBar As ScrollBarModel
    Private ReadOnly _hBar As ScrollBarModel
    Private _barPress As Boolean     ' the last mouse press was on a bar: swallow its click / double-click
    Private _wheelRest As Integer

    ''' <summary>Index among the visible rows of the first row shown.</summary>
    Private Function FirstVisibleIndex() As Integer
        Dim first As Integer = FirstDisplayedScrollingRowIndex
        If first <= 0 Then Return 0
        If Rows.GetRowCount(DataGridViewElementStates.Visible) = Rows.Count Then Return first
        Dim n As Integer = 0
        Dim r As Integer = Rows.GetFirstRow(DataGridViewElementStates.Visible)
        While r >= 0 AndAlso r < first
            n += 1
            r = Rows.GetNextRow(r, DataGridViewElementStates.Visible)
        End While
        Return n
    End Function

    Private Sub ScrollToVisibleRow(index As Integer)
        Dim visibleCount As Integer = Rows.GetRowCount(DataGridViewElementStates.Visible)
        If visibleCount = 0 Then Return
        index = Math.Max(0, Math.Min(index, visibleCount - 1))
        Dim row As Integer = index
        If visibleCount <> Rows.Count Then
            row = Rows.GetFirstRow(DataGridViewElementStates.Visible)
            For i As Integer = 1 To index
                row = Rows.GetNextRow(row, DataGridViewElementStates.Visible)
            Next
        End If
        If row < 0 OrElse row = FirstDisplayedScrollingRowIndex Then Return
        Try
            FirstDisplayedScrollingRowIndex = row
        Catch ex As InvalidOperationException
        Catch ex As ArgumentOutOfRangeException
        End Try
        SyncScrollBars()
    End Sub

    Private Sub SetHorizontalOffset(value As Integer)
        Try
            HorizontalScrollingOffset = Math.Max(0, value)
        Catch ex As ArgumentOutOfRangeException
        Catch ex As InvalidOperationException
        End Try
        SyncScrollBars()
    End Sub

    ''' <summary>Puts the bars where they belong and reads the grid's scroll position into them.</summary>
    Private Sub SyncScrollBars()
        If _vBar Is Nothing Then Return
        Dim t As Integer = ScrollBarModel.Thickness
        Dim top As Integer = If(ColumnHeadersVisible, ColumnHeadersHeight, 0)
        Dim view As Size = ClientSize
        Dim colsW As Integer = Columns.GetColumnsWidth(DataGridViewElementStates.Visible)
        Dim needH As Boolean = colsW > view.Width
        _vBar.Bounds = New Rectangle(view.Width - t, top, t, Math.Max(0, view.Height - top - If(needH, t, 0)))
        _vBar.SetRange(Rows.GetRowCount(DataGridViewElementStates.Visible), DisplayedRowCount(False), FirstVisibleIndex())
        _hBar.Bounds = New Rectangle(0, view.Height - t, Math.Max(0, view.Width - If(_vBar.IsNeeded, t, 0)), t)
        _hBar.SetRange(colsW, view.Width, HorizontalScrollingOffset)
    End Sub

    Protected Overrides Sub OnScroll(e As ScrollEventArgs)
        MyBase.OnScroll(e)
        SyncScrollBars()
        ' Scrolling blits the rows, thumb included: repaint the bar strips.
        _vBar.Invalidate()
        _hBar.Invalidate()
    End Sub

    Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
        Dim sideways As Boolean = (ModifierKeys And Keys.Shift) = Keys.Shift OrElse Not _vBar.IsNeeded
        If sideways AndAlso Not _hBar.IsNeeded Then Return   ' nothing to scroll: let the page scroll instead
        Dim lines As Integer = SystemInformation.MouseWheelScrollLines
        If lines <= 0 Then lines = Math.Max(1, _vBar.Viewport - 1)
        _wheelRest += e.Delta
        Dim n As Integer = CInt(Math.Truncate(_wheelRest * CDbl(lines) / 120.0))
        If n <> 0 Then
            _wheelRest -= CInt(Math.Round(n * 120.0 / lines))
            If sideways Then
                SetHorizontalOffset(_hBar.Value - n * UiHelper.Dpi(24))
            Else
                ScrollToVisibleRow(_vBar.Value - n)
            End If
        End If
        Dim h As HandledMouseEventArgs = TryCast(e, HandledMouseEventArgs)
        If h IsNot Nothing Then h.Handled = True
    End Sub

    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        _barPress = _vBar.MouseDown(e) OrElse _hBar.MouseDown(e)
        If _barPress Then Return
        MyBase.OnMouseDown(e)
    End Sub

    Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
        Dim onV As Boolean = _vBar.MouseMove(e)
        Dim onH As Boolean = _hBar.MouseMove(e)
        If onV OrElse onH Then
            If Cursor IsNot Cursors.Default Then Cursor = Cursors.Default
            Return
        End If
        MyBase.OnMouseMove(e)
    End Sub

    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        Dim onV As Boolean = _vBar.MouseUp(e)
        Dim onH As Boolean = _hBar.MouseUp(e)
        If onV OrElse onH OrElse _barPress Then Return
        MyBase.OnMouseUp(e)
    End Sub

    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _vBar.MouseLeave()
        _hBar.MouseLeave()
        MyBase.OnMouseLeave(e)
    End Sub

    Protected Overrides Sub OnClick(e As EventArgs)
        If _barPress Then Return
        MyBase.OnClick(e)
    End Sub

    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        If _barPress Then Return
        MyBase.OnMouseClick(e)
    End Sub

    Protected Overrides Sub OnDoubleClick(e As EventArgs)
        If _barPress Then Return
        MyBase.OnDoubleClick(e)
    End Sub

    Protected Overrides Sub OnMouseDoubleClick(e As MouseEventArgs)
        If _barPress Then Return
        MyBase.OnMouseDoubleClick(e)
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing AndAlso _vBar IsNot Nothing Then
            _vBar.Dispose()
            _hBar.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub

#End Region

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
        SyncScrollBars()
        _vBar.Paint(e.Graphics)
        _hBar.Paint(e.Graphics)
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
    ''' Hides the optional columns, one by one in the order given, until the minimum widths of the rest fit the grid,
    ''' and shows them again when there is room. A column hidden this way is still exported (Tag "export").
    ''' unwanted: columns the screen doesn't use right now (always hidden, not exported).
    ''' </summary>
    Public Sub FitColumns(unwanted As ICollection(Of String), ParamArray optionalColumns As String())
        Dim need As Integer = Columns.Cast(Of DataGridViewColumn)().Where(Function(c) Not unwanted.Contains(c.Name)).Sum(Function(c) c.MinimumWidth)
        Dim dropped As New HashSet(Of String)
        For Each col In optionalColumns
            If need <= ClientSize.Width Then Exit For
            If unwanted.Contains(col) Then Continue For
            dropped.Add(col)
            need -= Columns(col).MinimumWidth
        Next
        For Each c As DataGridViewColumn In Columns
            If Not unwanted.Contains(c.Name) AndAlso Not optionalColumns.Contains(c.Name) Then Continue For
            c.Tag = If(dropped.Contains(c.Name), "export", Nothing)
            Dim show As Boolean = Not unwanted.Contains(c.Name) AndAlso Not dropped.Contains(c.Name)
            If c.Visible <> show Then c.Visible = show
        Next

        ' Share the width out here: every column gets its minimum plus its part of what is left. (With the original
        ' weights the grid's own Fill can end up some pixels wider than the window when there is little to spare.)
        Dim shown As List(Of DataGridViewColumn) = Columns.Cast(Of DataGridViewColumn)().Where(Function(c) c.Visible).ToList()
        Dim spare As Single = Math.Max(0, ClientSize.Width - shown.Sum(Function(c) c.MinimumWidth))
        For Each c In Columns.Cast(Of DataGridViewColumn)().Where(Function(x) Not _weights.ContainsKey(x.Name))
            _weights(c.Name) = c.FillWeight
        Next
        Dim totalWeight As Single = shown.Sum(Function(c) _weights(c.Name))
        For Each c In shown
            c.FillWeight = c.MinimumWidth + spare * _weights(c.Name) / totalWeight
        Next
    End Sub

    ''' <summary>FitColumns: the weights the columns were added with.</summary>
    Private ReadOnly _weights As New Dictionary(Of String, Single)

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
            Case "Paid", RevenueRules.TextApproved, JournalRules.StatusPosted
                Return Tuple.Create(UiTheme.SuccessSoft, UiTheme.Success)
            Case "Partially Paid", RevenueRules.TextPending, JournalRules.StatusDraft
                Return Tuple.Create(UiTheme.LightGold, UiTheme.DarkGold)
            Case JournalRules.TextReversed, JournalRules.TypeReversal
                Return Tuple.Create(UiTheme.InfoSoft, UiTheme.SecondaryBlue)
            Case "Unpaid", RevenueRules.TextDuplicate, RevenueRules.TextRejected
                Return Tuple.Create(UiTheme.DangerSoft, UiTheme.Danger)
            Case Else
                Return Tuple.Create(UiTheme.PageBackground, UiTheme.TextMuted)
        End Select
    End Function

End Class
