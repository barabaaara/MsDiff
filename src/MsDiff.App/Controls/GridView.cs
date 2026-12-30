using System.Windows;
using System.Windows.Media;
using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Controls;

/// <summary>Excelのシート2つを、セルの格子で描く（表ビュー）。</summary>
public sealed class GridView : CellView
{
    private readonly WpfDrawSurface _surface = new();
    private readonly TextFitter _fitter;
    private WorkbookComparison? _book;
    private SheetComparison? _sheet;
    private CompareOptions? _options;
    private GridPainter? _painter;
    private HashSet<int>? _visibleColumns;

    public GridView() => _fitter = new TextFitter(c => _surface.GetAdvance(c));

    /// <summary>横のスクロールバーに付ける印。違うセルのある列を示す。</summary>
    public IReadOnlyList<BarMark> HorizontalMarks { get; private set; } = [];

    public override IComparedSection? Section => _sheet;
    public override bool HasLayout => _painter is not null;
    public override bool HasHorizontalBar => true;
    public override Size ContentSize => _painter is null ? default : new Size(_painter.Layout.ContentWidth, _painter.Layout.ContentHeight);
    public override double LineStep => _painter?.Layout.LineStep ?? 0;
    public override int ColumnCount => _painter?.Layout.ColumnCount ?? 0;

    private GridLayout Layout => _painter!.Layout;

    public void Show(WorkbookComparison book, SheetComparison sheet, CompareOptions options)
    {
        (_book, _sheet, _options) = (book, sheet, options);
        Reset();
    }

    public override void Clear()
    {
        (_book, _sheet) = (null, null);
        Reset();
    }

    protected override Box GetBody(Box pane) => _painter!.GetBody(pane);

    protected override double GetRowTop(int row) => Layout.GetRowTop(row);

    protected override int FindRow(double y) => Layout.FindRow(y);

    protected override int FindColumn(Side side, int row, double x) => Layout.FindColumn(x);

    protected override int FindShape(Side side, double x, double y) => _painter!.FindShape(side, x, y, _fitter);

    protected override (Side Side, int Column) GetTarget(Difference difference) =>
        (difference.Kind == ChangeKind.Deleted ? Side.Left : Side.Right, difference.StartColumn);

    protected override double GetTargetX(Difference difference)
    {
        double left, right;
        if (difference.IsShape)
        {
            var box = Layout.GetShapeBox(difference.Kind == ChangeKind.Deleted ? Side.Left : Side.Right, difference.Shape);
            (left, right) = (box.X, box.Right);
        }
        else
        {
            if (!difference.IsColumn && difference.Kind != ChangeKind.Modified) return ScrollX;
            left = Layout.GetColumnLeft(difference.StartColumn);
            right = Layout.GetColumnLeft(difference.StartColumn + Math.Max(1, difference.ColumnCount));
        }

        return left < ScrollX || right > ScrollX + Viewport.Width ? left - Viewport.Width / 3 : ScrollX;
    }

    /// <summary>列が見える位置へ横に動かす。</summary>
    public void GoToColumn(int column)
    {
        if (_painter is not null) ScrollTo(Layout.GetColumnLeft(column) - Viewport.Width / 3, ScrollY);
    }

    protected override Func<(double X, double Y)> SavePosition()
    {
        if (_painter is not { Layout: { RowCount: > 0, ColumnCount: > 0 } before }) return () => (ScrollX, ScrollY);
        var (row, column) = (before.FindRow(ScrollY), before.FindColumn(ScrollX));
        return () => (Layout.GetColumnLeft(column), Layout.GetRowTop(row));
    }

    protected override void CreateLayout()
    {
        _painter = _book is null || _sheet is null ? null : new GridPainter(_book, _sheet, new GridLayout(_book, _sheet, Zoom, PixelsPerDip), _options);
        (_visibleColumns, HorizontalMarks) = (null, []);
    }

    protected override void OnViewChanged()
    {
        UpdateHorizontalMarks();
        base.OnViewChanged();
    }

    /// <summary>表示中の行に違うセルか図形がある列は、印を濃くする。</summary>
    private void UpdateHorizontalMarks()
    {
        if (_painter is null || _sheet is null) return;
        var visible = new HashSet<int>();
        if (Layout.RowCount > 0)
        {
            var last = Layout.FindRow(ScrollY + Viewport.Height - 0.01);
            var first = Layout.FindRow(ScrollY);
            for (var row = first; row <= last; row++) visible.UnionWith(_painter.GetChanges(row).Select(c => c.Column));
            foreach (var difference in _sheet.Differences.Where(d => d.IsShape && d.StartRow <= last && d.StartRow + d.RowCount > first))
            {
                var box = Layout.GetShapeBox(difference.Kind == ChangeKind.Deleted ? Side.Left : Side.Right, difference.Shape);
                for (var column = Layout.FindColumn(box.X); column <= Layout.FindColumn(box.Right - 0.01); column++) visible.Add(column);
            }
        }

        if (_visibleColumns is not null && visible.SetEquals(_visibleColumns)) return;
        _visibleColumns = visible;
        var marks = new List<BarMark>();
        for (var column = 0; column < _sheet.ChangedColumns.Length; column++)
        {
            if (!_sheet.ChangedColumns[column]) continue;
            var left = Layout.GetColumnLeft(column);
            var isStrong = visible.Contains(column) || _sheet.Columns[column].Kind != ChangeKind.Same;
            marks.Add(new BarMark(left, Layout.GetColumnLeft(column + 1) - left, column, isStrong));
        }

        HorizontalMarks = marks;
    }

    public override string? CreateSelectedText() => _painter is not null && Selection is { } range ? _painter.CreateTabSeparatedText(range) : null;

    protected override void Draw(DrawingContext context, PaneLayout panes, GridState state)
    {
        _surface.Begin(context, PixelsPerDip);
        _painter!.Draw(_surface, _fitter, Side.Left, panes.LeftPane, state);
        _painter.Draw(_surface, _fitter, Side.Right, panes.RightPane, state);
    }
}
