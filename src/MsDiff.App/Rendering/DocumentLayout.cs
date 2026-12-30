using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>折り返した1行。</summary>
/// <param name="Start">項目の文字の中での、行の先頭の位置。</param>
/// <param name="X">文字の左端から、行の先頭までの距離。段落番号の付いた段落では、番号の分だけ右に寄せる。</param>
/// <param name="Number">行の前に付ける、自動の段落番号。</param>
public readonly record struct DocLine(string Text, int Start, double X = 0, string? Number = null);

/// <summary>段落、または表のセル1つの配置。位置は、項目の左上からの距離。</summary>
public sealed record DocCellLayout(double X, double Width, double TextX, double TextY, IReadOnlyList<DocLine> Lines);

/// <summary>
/// 左右を揃えた文書の、項目ごとの位置を計算する。対応する項目は、高いほうに合わせて位置を揃える。
/// 折り返しの計算は軽いので、全体を先に計算する。
/// </summary>
public sealed class DocumentLayout
{
    /// <summary>項目の背景の左右の余白。</summary>
    private const double Edge = 6;

    /// <summary>項目の背景から文字までの余白。</summary>
    private const double Indent = 8;
    private const double ShapeIndent = 18;

    /// <summary>箇条書きの1段の字下げ。</summary>
    private const double LevelIndent = 18;
    private const double CellPadding = 6;
    private const double LineSpacing = 1.5;

    /// <summary>段落番号と文字の間。文字の大きさを1としたときの値。</summary>
    private const double NumberGap = 0.5;

    private readonly DocumentComparison _document;
    private readonly LineBreaker _normal;
    private readonly LineBreaker _bold;
    private readonly double _pixelsPerDip;
    private readonly double[] _tops;
    private readonly Dictionary<(Side, int), DocCellLayout[]> _cells = [];
    private readonly List<TextRange> _ranges = [];

    /// <param name="leftWidth">左の表示領域の幅。</param>
    /// <param name="zoom">拡大率。1で等倍。</param>
    /// <param name="pixelsPerDip">画面の拡大率。線と文字がぼやけないように、位置を画面のピクセルに合わせるために使う。</param>
    public DocumentLayout(DocumentComparison document, double leftWidth, double rightWidth, double zoom, double pixelsPerDip, LineBreaker normal, LineBreaker bold)
    {
        (_document, LeftWidth, RightWidth, Zoom, _pixelsPerDip, _normal, _bold) = (document, leftWidth, rightWidth, zoom, pixelsPerDip, normal, bold);
        LineStep = Snap(24 * zoom);

        _tops = new double[document.Rows.Length + 1];
        for (var row = 0; row < document.Rows.Length; row++)
        {
            var left = document.GetItem(Side.Left, row);
            var right = document.GetItem(Side.Right, row);
            var height = left is null ? 0 : GetHeight(left, leftWidth);
            if (right is not null && (left is null || document.Rows[row].Kind != ChangeKind.Same || leftWidth != rightWidth || left.Text != right.Text || HasNumbers(left) || HasNumbers(right)))
                height = Math.Max(height, GetHeight(right, rightWidth));
            _tops[row + 1] = _tops[row] + Snap(height);
        }
    }

    public double LeftWidth { get; }
    public double RightWidth { get; }
    public double Zoom { get; }

    /// <summary>画面の1ピクセルの大きさ。</summary>
    public double Pixel => 1 / _pixelsPerDip;

    /// <summary>矢印キーで動く量。</summary>
    public double LineStep { get; }

    public int RowCount => _tops.Length - 1;
    public double ContentHeight => _tops[^1];

    public double GetRowTop(int row) => _tops[row];

    /// <summary>位置にある項目の番号。範囲の外なら、最も近い項目。</summary>
    public int FindRow(double y)
    {
        var index = Array.BinarySearch(_tops, y);
        if (index < 0) index = ~index - 1;
        return Math.Clamp(index, 0, Math.Max(0, RowCount - 1));
    }

    /// <summary>項目の中で、横の位置にあるセルの番号。その側に項目がないときは、反対側の項目の形で探す。</summary>
    public int FindCell(Side side, int row, double x)
    {
        var item = _document.GetItem(side, row) ?? _document.GetItem(side == Side.Left ? Side.Right : Side.Left, row)!;
        var index = 0;
        foreach (var (_, left, _, _) in GetCellAreas(item, GetPaneWidth(side)).Skip(1))
        {
            if (x < left) break;
            index++;
        }

        return index;
    }

    private double GetPaneWidth(Side side) => side == Side.Left ? LeftWidth : RightWidth;

    /// <summary>位置や大きさを、画面のピクセルに合わせる。</summary>
    public double Snap(double value) => Math.Round(value * _pixelsPerDip) / _pixelsPerDip;

    /// <summary>文字の大きさ。見出しは、階層が上のものほど大きくする。</summary>
    public double GetFontSize(DocItem item) => Zoom * (item switch
    {
        { Kind: DocItemKind.Label } => 12,
        { Kind: DocItemKind.Slide } => 17,
        { HeadingLevel: 1 } => 20,
        { HeadingLevel: 2 } => 17,
        { HeadingLevel: 3 } => 15.5,
        _ => 14,
    });

    public double GetLineHeight(DocItem item) => Snap(GetFontSize(item) * LineSpacing);

    /// <summary>項目の背景の範囲。表示領域の左端からの位置と幅。</summary>
    public (double X, double Width) GetArea(double paneWidth) => (Snap(Edge * Zoom), Math.Max(1, paneWidth - 2 * Snap(Edge * Zoom)));

    private static double GetTopPadding(DocItem item) => item.HeadingLevel > 0 ? 10 : item.Kind switch
    {
        DocItemKind.Slide => 5,
        DocItemKind.TableRow => 4,
        _ => 3,
    };

    private static double GetBottomPadding(DocItem item) => item.Kind is DocItemKind.TableRow or DocItemKind.Slide ? 5 : 3;

    private double GetHeight(DocItem item, double paneWidth)
    {
        var count = 1;
        foreach (var (cell, _, _, width) in GetCellAreas(item, paneWidth))
        {
            count = Math.Max(count, BreakLines(item, cell, width).Count);
        }

        return count * GetLineHeight(item) + (GetTopPadding(item) + GetBottomPadding(item)) * Zoom;
    }

    private static bool HasNumbers(DocItem item) => item.Cells.Any(c => c.Numbers.Count > 0);

    /// <summary>セルの文字を折り返す。自動の段落番号が付いた段落は、番号の右側で折り返す。</summary>
    private List<DocLine> BreakLines(DocItem item, DocCell cell, double width)
    {
        var (breaker, size, lines) = (GetBreaker(item), GetFontSize(item), new List<DocLine>());
        var position = 0;
        foreach (var number in cell.Numbers)
        {
            if (number.Start > position) AddText(position, number.Start - 1, 0, null); // 間にある、番号のない段落
            var end = number.Start + number.Length;
            var indent = breaker.Measure(number.Text, 0, number.Text.Length) + NumberGap;
            if (indent * size <= width / 2 || (number.Length == 0 && indent * size <= width))
            {
                AddText(number.Start, end, indent, number.Text);
            }
            else
            {
                // 幅が足りないときは、番号だけの行を作る
                _ranges.Clear();
                breaker.Break(number.Text, 0, number.Text.Length, width / size, _ranges);
                lines.AddRange(_ranges.Select(r => new DocLine("", number.Start, 0, number.Text.Substring(r.Start, r.Length))));
                if (number.Length > 0) AddText(number.Start, end, 0, null);
            }

            position = end + 1;
        }

        if (position <= cell.Text.Length) AddText(position, cell.Text.Length, 0, null);
        return lines;

        void AddText(int start, int end, double indent, string? number)
        {
            _ranges.Clear();
            breaker.Break(cell.Text, start, end, width / size - indent, _ranges);
            foreach (var range in _ranges)
            {
                lines.Add(new DocLine(cell.Text.Substring(range.Start, range.Length), range.Start, Snap(indent * size), number));
                number = null; // 番号は最初の行だけに付ける
            }
        }
    }

    private LineBreaker GetBreaker(DocItem item) => IsBold(item) ? _bold : _normal;

    public static bool IsBold(DocItem item) => item.HeadingLevel > 0 || item.Kind == DocItemKind.Slide;

    /// <summary>項目の背景の左端から、文字までの距離。</summary>
    private static double GetIndent(DocItem item) => item.Kind == DocItemKind.TableRow ? CellPadding : (item.IsInShape ? ShapeIndent : Indent) + item.IndentLevel * LevelIndent;

    /// <summary>セルごとの、枠と文字の横の範囲。</summary>
    private IEnumerable<(DocCell Cell, double X, double Width, double TextWidth)> GetCellAreas(DocItem item, double paneWidth)
    {
        var (x, width) = GetArea(paneWidth);
        if (item.Kind != DocItemKind.TableRow)
        {
            yield return (item.Cells[0], x, width, Math.Max(1, width - (GetIndent(item) + Indent) * Zoom));
            yield break;
        }

        // 端数が積み重なって右端がずれないように、割合の合計から位置を求める
        double total = 0;
        foreach (var cell in item.Cells)
        {
            var left = x + Snap(width * total);
            total += cell.Width;
            var right = x + Snap(width * Math.Min(1, total));
            yield return (cell, left, right - left, Math.Max(1, right - left - 2 * CellPadding * Zoom));
        }
    }

    /// <summary>項目の中の、文字の配置。同じ項目を何度も描くので、計算結果を使い回す。</summary>
    public DocCellLayout[] GetCells(Side side, int row)
    {
        if (_cells.TryGetValue((side, row), out var cells)) return cells;
        if (_cells.Count > 5_000) _cells.Clear();
        if (_document.GetItem(side, row) is not { } item) return _cells[(side, row)] = [];

        var indent = GetIndent(item);
        var result = new List<DocCellLayout>();
        foreach (var (cell, x, width, textWidth) in GetCellAreas(item, GetPaneWidth(side)))
        {
            result.Add(new DocCellLayout(x, width, x + Snap(indent * Zoom), Snap(GetTopPadding(item) * Zoom), BreakLines(item, cell, textWidth)));
        }

        return _cells[(side, row)] = [.. result];
    }

    /// <summary>行の中の範囲の、文字の左端からの横の位置。</summary>
    public (double Start, double End) MeasureRange(DocItem item, DocLine line, int start, int end)
    {
        var (breaker, size) = (GetBreaker(item), GetFontSize(item));
        return (line.X + Snap(breaker.Measure(line.Text, 0, start) * size), line.X + Snap(breaker.Measure(line.Text, 0, end) * size));
    }
}
