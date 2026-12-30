using System.Windows;
using System.Windows.Media;
using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Controls;

/// <summary>Wordの文書2つを、段落と表を上から順に並べて描く（文書ビュー）。幅に合わせて折り返すので、横にはスクロールしない。</summary>
public sealed class DocumentView : CellView
{
    private readonly WpfDrawSurface _surface = new();
    private readonly LineBreaker _normal;
    private readonly LineBreaker _bold;
    private DocumentComparison? _document;
    private CompareOptions _options = CompareOptions.Default;
    private DocumentLayout? _layout;
    private DocumentPainter? _painter;

    public DocumentView()
    {
        _normal = new LineBreaker(c => _surface.GetAdvance(c));
        _bold = new LineBreaker(c => _surface.GetAdvance(c, bold: true));
    }

    public override IComparedSection? Section => _document;
    public override bool HasLayout => _layout is not null;
    public override bool HasHorizontalBar => false;
    public override Size ContentSize => new(0, _layout?.ContentHeight ?? 0);
    public override double LineStep => _layout?.LineStep ?? 0;
    public override int ColumnCount => 1;

    protected override bool NeedsLayout => _document is not null && (_layout is null || _layout.LeftWidth != Panes.LeftPane.Width || _layout.RightWidth != Panes.RightPane.Width);

    public void Show(DocumentComparison document, CompareOptions options)
    {
        (_document, _options) = (document, options);
        Reset();
    }

    public override void Clear()
    {
        _document = null;
        Reset();
    }

    protected override void CreateLayout()
    {
        var (left, right) = (Panes.LeftPane.Width, Panes.RightPane.Width);
        var canDraw = _document is not null && left > 0 && right > 0; // 画面に置かれる前は、折り返す幅が決まらない
        _layout = canDraw ? new DocumentLayout(_document!, left, right, Zoom, PixelsPerDip, _normal, _bold) : null;
        _painter = canDraw ? new DocumentPainter(_document!, _options, _layout!) : null;
    }

    protected override Func<(double X, double Y)> SavePosition()
    {
        if (_layout is not { RowCount: > 0 } before) return () => (0, 0);
        var row = before.FindRow(ScrollY);
        var (top, bottom) = (before.GetRowTop(row), before.GetRowTop(row + 1));
        var ratio = bottom > top ? (ScrollY - top) / (bottom - top) : 0;
        return () => _layout is not { } after ? (0, 0) : (0, after.GetRowTop(row) + (after.GetRowTop(row + 1) - after.GetRowTop(row)) * ratio);
    }

    protected override Box GetBody(Box pane) => pane;

    protected override double GetRowTop(int row) => _layout!.GetRowTop(row);

    protected override int FindRow(double y) => _layout!.FindRow(y);

    protected override int FindColumn(Side side, int row, double x) => _layout!.FindCell(side, row, x);

    protected override (Side Side, int Column) GetTarget(Difference difference) => _document!.GetTarget(difference);

    public override string? CreateSelectedText() => _painter is not null && Selection is { } range ? _painter.CreateText(range) : null;

    protected override void Draw(DrawingContext context, PaneLayout panes, GridState state)
    {
        _surface.Begin(context, PixelsPerDip);
        _painter!.Draw(_surface, Side.Left, panes.LeftPane, state);
        _painter.Draw(_surface, Side.Right, panes.RightPane, state);
    }
}
