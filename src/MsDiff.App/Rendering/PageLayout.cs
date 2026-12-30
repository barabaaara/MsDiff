using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>実物表示で、ページを縦に並べたときの位置を計算する。</summary>
public sealed class PageLayout
{
    /// <summary>ページの間と、周りの余白。</summary>
    private const double Margin = 12;

    /// <summary>1ポイントの大きさ。これより大きくすると、実際の紙より大きくなる。</summary>
    private const double ActualSize = 96.0 / 72;

    private readonly PageComparison _pages;
    private readonly double[] _tops;
    private readonly int[][] _rowOfPage;
    private readonly double _paneWidthLeft;
    private readonly double _paneWidthRight;
    private readonly double _pixelsPerDip;
    private readonly double _sheetWidth;

    /// <param name="zoom">1のとき、最も幅の広いページが、ちょうど表示領域に収まる。ただし、実際の紙よりは大きくしない。</param>
    public PageLayout(PageComparison pages, double paneWidthLeft, double paneWidthRight, double zoom, double pixelsPerDip)
    {
        (_pages, _paneWidthLeft, _paneWidthRight, _pixelsPerDip) = (pages, paneWidthLeft, paneWidthRight, pixelsPerDip);
        var widest = pages.Left.Pages.Concat(pages.Right.Pages).Select(p => p.Width).DefaultIfEmpty(1).Max();
        Scale = Math.Clamp((Math.Min(paneWidthLeft, paneWidthRight) - Margin * 2) / widest, 0.05, ActualSize) * zoom;
        _sheetWidth = Snap(widest * Scale);
        ContentWidth = zoom > 1 ? _sheetWidth + Margin * 2 : 0;
        _tops = new double[pages.Rows.Length + 1];
        _tops[0] = Snap(Margin);
        for (var i = 0; i < pages.Rows.Length; i++) _tops[i + 1] = _tops[i] + Math.Max(GetHeight(Side.Left, i), GetHeight(Side.Right, i)) + Snap(Margin);
        _rowOfPage = [.. new[] { Side.Left, Side.Right }.Select(side =>
        {
            var rows = new int[pages.GetSide(side).Pages.Count];
            for (var i = 0; i < pages.Rows.Length; i++) if (pages.Rows[i].GetPage(side) is >= 0 and var page) rows[page] = i;
            return rows;
        })];
    }

    /// <summary>1ポイントを、画面のどれだけの長さで描くか。</summary>
    public double Scale { get; }

    /// <summary>横にスクロールするときの、内容の幅。収まっているときは0。</summary>
    public double ContentWidth { get; }

    public double ContentHeight => _tops[^1];

    public double GetTop(int row) => _tops[row];

    /// <summary>指定した高さにあるページの組。</summary>
    public int FindRow(double y)
    {
        var index = Array.BinarySearch(_tops, y);
        return Math.Clamp(index >= 0 ? index : ~index - 1, 0, Math.Max(0, _tops.Length - 2));
    }

    private double GetHeight(Side side, int row) => _pages.Rows[row].GetPage(side) is >= 0 and var page ? Snap(_pages.GetSide(side).Pages[page].Height * Scale) : 0;

    /// <summary>ページの位置。横は、表示領域の左端からの距離（横のスクロールは含まない）。</summary>
    public Box GetPageBox(Side side, int page)
    {
        var size = _pages.GetSide(side).Pages[page];
        var width = Snap(size.Width * Scale);
        var area = ContentWidth > 0 ? Math.Max(ContentWidth, GetPaneWidth(side)) : GetPaneWidth(side);
        return new Box(Snap((area - width) / 2), _tops[_rowOfPage[(int)side][page]], width, Snap(size.Height * Scale));
    }

    private double GetPaneWidth(Side side) => side == Side.Left ? _paneWidthLeft : _paneWidthRight;

    public Box GetBox(Side side, PageBox box)
    {
        var page = GetPageBox(side, box.Page);
        return new Box(page.X + box.Box.X * Scale, page.Y + box.Box.Y * Scale, box.Box.Width * Scale, box.Box.Height * Scale);
    }

    public double GetY(Side side, PagePoint point) => _tops[_rowOfPage[(int)side][point.Page]] + point.Y * Scale;

    /// <summary>差分の位置。分からないときはnull。</summary>
    public double? GetY(Side side, int difference) => _pages.GetPosition(side, difference) is { } point ? GetY(side, point) : null;

    /// <summary>縦のスクロールバーに付ける印。この側に違いのない差分は、対応する位置に薄い印を付ける。</summary>
    public BarMark[] CreateMarks(Side side)
    {
        var result = new List<BarMark>();
        for (var i = 0; i < _pages.Document.Differences.Length; i++)
        {
            if (!_pages.IsShown(i) || GetY(side, i) is not { } top) continue;
            var mark = _pages.GetSide(side).Marks[i];
            result.Add(new BarMark(top, mark is null ? 0 : GetY(side, mark.End) - top, i, mark is not null));
        }

        return [.. result];
    }

    /// <summary>
    /// Wordの、段落の行と高さの対応。ページのどこにあるかが分かるのは差分だけなので、その間は、等間隔に並んでいるとみなして求める。
    /// </summary>
    private List<(int Row, double Y)> CreateGuides()
    {
        var result = new List<(int Row, double Y)> { (0, 0) };
        for (var i = 0; i < _pages.Document.Differences.Length; i++)
        {
            // ヘッダーや脚注は、行の順番と高さの順番が合わないので除く
            if (GetY(Side.Left, i) is { } y && y >= result[^1].Y && _pages.Document.Differences[i].StartRow > result[^1].Row) result.Add((_pages.Document.Differences[i].StartRow, y));
        }

        result.Add((_pages.Document.Rows.Length, ContentHeight));
        return result;
    }

    /// <summary>行の、左側でのおおよその高さ。</summary>
    public double EstimateY(int row)
    {
        var guides = CreateGuides();
        var next = Math.Max(1, guides.FindIndex(1, g => g.Row >= row));
        var (from, to) = (guides[next - 1], guides[next]);
        return from.Row == to.Row ? to.Y : from.Y + (to.Y - from.Y) * (row - from.Row) / (to.Row - from.Row);
    }

    /// <summary>左側の高さにある、おおよその行。</summary>
    public int EstimateRow(double y)
    {
        var guides = CreateGuides();
        var next = guides.FindIndex(1, g => g.Y >= y);
        if (next < 0) return guides[^1].Row;
        var (from, to) = (guides[next - 1], guides[next]);
        return to.Y <= from.Y ? to.Row : from.Row + (int)((to.Row - from.Row) * Math.Max(0, y - from.Y) / (to.Y - from.Y));
    }

    private double Snap(double value) => Math.Round(value * _pixelsPerDip) / _pixelsPerDip;
}
