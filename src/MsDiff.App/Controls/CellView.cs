using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MsDiff.App.Rendering;
using MsDiff.Core.Model;

namespace MsDiff.App.Controls;

/// <summary>行とセルを並べて描くビュー。Excelの表と、WordとPowerPointの簡易表示で共通の、選択を受け持つ。</summary>
public abstract class CellView : CompareView
{
    private readonly DispatcherTimer _dragTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private CellRange? _selection;

    /// <summary>行の差分の番号。上から順に並ぶ。列と図形の差分は、行の差分と重なるので除く。</summary>
    private int[] _rowDifferences = [];

    /// <summary>選択を始めたセル。ドラッグとShift + クリックで、ここからの範囲を選ぶ。</summary>
    private (int Row, int Column) _anchor;
    private DragPart? _dragging;

    protected CellView() => _dragTimer.Tick += (_, _) => ContinueDrag();

    /// <summary>ドラッグで選んでいる対象。</summary>
    private enum DragPart
    {
        Cells,
        Rows,
        Columns,
    }

    public override CellRange? Selection => _selection;

    // ---- 表示する内容。派生クラスが決める ----

    public abstract int ColumnCount { get; }

    protected abstract double GetRowTop(int row);

    protected abstract int FindRow(double y);

    protected abstract int FindColumn(Side side, int row, double x);

    /// <summary>位置にある図形の番号。なければ-1。</summary>
    protected virtual int FindShape(Side side, double x, double y) => -1;

    /// <summary>差分へ移動したときに選ぶセル。</summary>
    protected abstract (Side Side, int Column) GetTarget(Difference difference);

    /// <summary>差分が見えるようにする、横のスクロール位置。</summary>
    protected virtual double GetTargetX(Difference difference) => ScrollX;

    protected abstract void Draw(DrawingContext context, PaneLayout panes, GridState state);

    protected sealed override void Draw(DrawingContext context, PaneLayout panes) =>
        Draw(context, panes, new GridState(ScrollX, ScrollY, CurrentIndex >= 0 ? Section!.Differences[CurrentIndex] : null, _selection));

    private int RowCount => Section?.Rows.Length ?? 0;

    protected override void Reset()
    {
        _selection = null;
        _anchor = default;
        var differences = Section?.Differences ?? [];
        _rowDifferences = [.. Enumerable.Range(0, differences.Length).Where(i => !differences[i].IsColumn && !differences[i].IsShape)];
        base.Reset();
    }

    protected override BarMark[] CreateVerticalMarks(Side side)
    {
        var section = Section!;
        var marks = new List<BarMark>(section.Differences.Length);
        for (var i = 0; i < section.Differences.Length; i++)
        {
            var difference = section.Differences[i];
            if (difference.IsColumn) continue; // 列の追加・削除は、横のスクロールバーに示す
            var top = GetRowTop(difference.StartRow);
            marks.Add(new BarMark(top, GetRowTop(difference.StartRow + difference.RowCount) - top, i));
        }

        return [.. marks];
    }

    // ---- 移動 ----

    public override void GoTo(int index)
    {
        if (!HasLayout || ColumnCount == 0 || Section is not { } section || index < 0 || index >= section.Differences.Length) return;
        CurrentIndex = index;
        var difference = section.Differences[index];
        if (RowCount > 0)
        {
            var (side, column) = GetTarget(difference);
            Select(side, (difference.StartRow, column), difference.Shape);
        }

        var y = ScrollY;
        if (!difference.IsColumn)
        {
            var top = GetRowTop(difference.StartRow);
            var bottom = GetRowTop(difference.StartRow + difference.RowCount);
            if (top < ScrollY || bottom > ScrollY + Viewport.Height) y = top - Viewport.Height / 3; // 前後の行も見えるように、上から3分の1に置く
        }

        ScrollTo(GetTargetX(difference), y);
    }

    /// <summary>注目している行。選んだ行が見えていればその行、見えていなければ一番上の行。</summary>
    public override int ActiveRow
    {
        get
        {
            if (!HasLayout || RowCount == 0) return 0;
            if (Selection is { } range && GetRowTop(range.Top) < ScrollY + Viewport.Height && GetRowTop(range.Top + 1) > ScrollY) return range.Top;
            return FindRow(ScrollY + LineStep / 2);
        }
    }

    public override void GoToRows(int first, int count)
    {
        if (!HasLayout || Section is not { } section) return;
        var index = Array.FindIndex(section.Differences, d => d.StartRow >= first && d.StartRow < first + count);
        if (index >= 0) GoTo(index);
        else Select(section.Rows[first].Right >= 0 ? Side.Right : Side.Left, (first, 0));

        // 先頭を一番上に出す。それで差分が見えなくなるときは、差分の位置を優先する
        var top = GetRowTop(first);
        if (index < 0 || GetRowTop(section.Differences[index].StartRow + 1) <= top + Viewport.Height) ScrollTo(ScrollX, top);
    }

    public override void ShowRow(int row)
    {
        if (HasLayout && RowCount > 0) ScrollTo(ScrollX, GetRowTop(Math.Clamp(row, 0, RowCount - 1)));
    }

    /// <param name="shape">図形を選ぶときの番号。</param>
    private void Select(Side side, (int Row, int Column) cell, int shape = -1)
    {
        _anchor = cell;
        _selection = CellRange.Between(side, cell, cell) with { Shape = shape };
    }

    // ---- マウス ----

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
        if (!HasLayout || RowCount == 0 || ColumnCount == 0) return;

        var point = e.GetPosition(this);
        var panes = Panes;
        Side side;
        if (panes.LeftPane.Contains(point.X, point.Y)) side = Side.Left;
        else if (panes.RightPane.Contains(point.X, point.Y)) side = Side.Right;
        else return;

        var body = GetBody(side == Side.Left ? panes.LeftPane : panes.RightPane);
        double x = point.X - body.X + ScrollX, y = point.Y - body.Y + ScrollY;
        bool onRowHeader = point.X < body.X, onColumnHeader = point.Y < body.Y;
        var isRightOfContent = HasHorizontalBar && x >= ContentSize.Width;
        if ((!onColumnHeader && y >= ContentSize.Height) || (!onRowHeader && isRightOfContent)) return; // 表の外の余白

        if (onRowHeader && onColumnHeader)
        {
            SelectAll(side);
            return;
        }

        if (!onRowHeader && !onColumnHeader && FindShape(side, x, y) is >= 0 and var shape)
        {
            Select(side, (FindRow(y), FindColumn(side, FindRow(y), x)), shape);
            if (Array.FindIndex(Section!.Differences, d => d.Shape == shape) is >= 0 and var pressed) CurrentIndex = pressed;
            OnViewChanged();
            return;
        }

        _dragging = onRowHeader ? DragPart.Rows : onColumnHeader ? DragPart.Columns : DragPart.Cells;
        var extends = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && Selection?.Side == side;
        if (!extends)
        {
            var row = onColumnHeader ? 0 : FindRow(y);
            _anchor = (row, onRowHeader ? 0 : FindColumn(side, row, x));
        }

        CaptureMouse();
        _dragTimer.Start();
        ExtendSelection(side, x, y);

        // 差分のある行を押したら、その差分を現在の差分にする
        if (_dragging == DragPart.Cells && !extends && FindDifference(_anchor.Row) is >= 0 and var index) CurrentIndex = index;
        OnViewChanged();
    }

    private int FindDifference(int row)
    {
        int low = 0, high = _rowDifferences.Length - 1;
        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            var difference = Section!.Differences[_rowDifferences[middle]];
            if (row >= difference.StartRow + difference.RowCount) low = middle + 1;
            else if (row < difference.StartRow) high = middle - 1;
            else return _rowDifferences[middle];
        }

        return -1;
    }

    /// <summary>始めたセルから、指定した位置のセルまでを選ぶ。</summary>
    private void ExtendSelection(Side side, double x, double y)
    {
        var from = _anchor;
        var row = FindRow(y);
        var to = (Row: row, Column: FindColumn(side, row, x));
        if (_dragging == DragPart.Rows) (from.Column, to.Column) = (0, ColumnCount - 1);
        if (_dragging == DragPart.Columns) (from.Row, to.Row) = (0, RowCount - 1);
        _selection = CellRange.Between(side, from, to);
    }

    /// <summary>ドラッグ中に、範囲を広げる。表の外まで動かしたら、その向きへスクロールする。</summary>
    private void ContinueDrag()
    {
        if (_dragging is not { } part || !HasLayout || Selection is not { } selection) return;
        var point = Mouse.GetPosition(this);
        var body = GetBody(selection.Side == Side.Left ? Panes.LeftPane : Panes.RightPane);
        var dx = part == DragPart.Rows ? 0 : point.X < body.X ? point.X - body.X : point.X > body.Right ? point.X - body.Right : 0;
        var dy = part == DragPart.Columns ? 0 : point.Y < body.Y ? point.Y - body.Y : point.Y > body.Bottom ? point.Y - body.Bottom : 0;
        var (scrollX, scrollY) = (ScrollX, ScrollY);
        if (dx != 0 || dy != 0) ScrollTo(ScrollX + dx, ScrollY + dy);

        ExtendSelection(selection.Side, Math.Clamp(point.X, body.X, body.Right - 1) - body.X + ScrollX, Math.Clamp(point.Y, body.Y, body.Bottom - 1) - body.Y + ScrollY);
        if (Selection != selection || scrollX != ScrollX || scrollY != ScrollY) OnViewChanged();
    }

    protected override void OnMouseMove(MouseEventArgs e) => ContinueDrag();

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _dragging = null;
        _dragTimer.Stop();
    }

    private void SelectAll(Side side)
    {
        if (!HasLayout || RowCount == 0 || ColumnCount == 0) return;
        _anchor = default;
        _selection = new CellRange(side, 0, 0, RowCount - 1, ColumnCount - 1);
        OnViewChanged();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (HasLayout && e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SelectAll(Selection?.Side ?? Side.Left);
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }
}
