using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>実物表示のページの大きさ。単位はポイント（1/72インチ）。</summary>
public readonly record struct PageSize(double Width, double Height);

/// <summary>ページの中の四角形。位置は、ページの左上からのポイント。</summary>
public readonly record struct PageBox(int Page, Box Box);

/// <summary>ページの中の高さ。</summary>
public readonly record struct PagePoint(int Page, double Y);

/// <summary>差分1件が、実物表示のどこにあるか。</summary>
/// <param name="Boxes">色の付いた部分。近いもの同士は1つにまとめてある。</param>
/// <param name="End">最後の部分の下端。ヘッダーのように同じものが何度も出るときは、最初のものの下端。</param>
public sealed record MarkLocation(IReadOnlyList<PageBox> Boxes, PagePoint Start, PagePoint End);

/// <summary>実物表示の片側。</summary>
/// <param name="Marks">差分ごとの位置。この側に違いがないか、表示に出ていないときはnull。</param>
/// <param name="Anchors">この側に違いのない差分の、対応する位置。分からないときはnull。</param>
public sealed record PageSide(IReadOnlyList<PageSize> Pages, MarkLocation?[] Marks, PagePoint?[] Anchors);

/// <summary>横に並べるページの組。片側にないときは-1。</summary>
public readonly record struct PageRow(int Left, int Right)
{
    public int GetPage(Side side) => side == Side.Left ? Left : Right;
}

/// <summary>実物表示で見せる、左右のページと差分の位置。</summary>
public sealed class PageComparison
{
    private readonly PagePoint?[][] _positions;

    public PageComparison(DocumentComparison document, PageSide left, PageSide right)
    {
        (Document, Left, Right) = (document, left, right);
        Rows = CreateRows();
        _positions = [CreatePositions(Side.Left), CreatePositions(Side.Right)];
    }

    public DocumentComparison Document { get; }
    public PageSide Left { get; }
    public PageSide Right { get; }

    /// <summary>PowerPointでは対応するスライド同士、Wordでは同じ番号のページ同士を並べる。</summary>
    public PageRow[] Rows { get; }

    /// <summary>対応するスライド同士を並べているか。並べていないWordでは、差分へ移動するたびに、左右の位置を合わせる。</summary>
    public bool IsAligned => Document.Slides.Count > 0;

    public PageSide GetSide(Side side) => side == Side.Left ? Left : Right;

    /// <summary>差分が、左右のどちらかに色で示されているか。ノートの差分などは、実物表示には出ない。</summary>
    public bool IsShown(int difference) => Left.Marks[difference] is not null || Right.Marks[difference] is not null;

    /// <summary>差分の位置。片側にしかない差分では、反対側の対応する位置を返す。分からないときはnull。</summary>
    public PagePoint? GetPosition(Side side, int difference) => _positions[(int)side][difference];

    private PageRow[] CreateRows()
    {
        if (IsAligned)
        {
            return [.. Document.Slides.Select(s => new PageRow(GetPage(s.Left, Left), GetPage(s.Right, Right)))];

            static int GetPage(Slide? slide, PageSide side) => slide is not null && slide.Number <= side.Pages.Count ? slide.Number - 1 : -1;
        }

        return [.. Enumerable.Range(0, Math.Max(Left.Pages.Count, Right.Pages.Count)).Select(i => new PageRow(i < Left.Pages.Count ? i : -1, i < Right.Pages.Count ? i : -1))];
    }

    private PagePoint?[] CreatePositions(Side side)
    {
        var (own, other) = side == Side.Left ? (Left, Right) : (Right, Left);
        var result = new PagePoint?[Document.Differences.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = own.Marks[i]?.Start ?? own.Anchors[i];
            if (result[i] is not null) continue;
            if (IsAligned) result[i] = FindOnSlide(side, i);
            else if (other.Marks[i] is { } mark && mark.Start.Page < own.Pages.Count) result[i] = mark.Start; // ヘッダーなどは、反対側と同じ場所とみなす
        }

        return result;
    }

    /// <summary>スライドの中の、反対側と同じ高さ。反対側にも出ていないときは、スライドの先頭。</summary>
    private PagePoint? FindOnSlide(Side side, int difference)
    {
        var row = FindSlide(Document.Differences[difference].StartRow);
        var (page, opposite) = side == Side.Left ? (Rows[row].Left, Right) : (Rows[row].Right, Left);
        return page < 0 ? null : new PagePoint(page, opposite.Marks[difference]?.Start.Y ?? 0);
    }

    /// <summary>項目の並びの番号から、スライドの組を探す。</summary>
    public int FindSlide(int row)
    {
        int low = 0, high = Document.Slides.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (Document.Slides[middle].FirstRow <= row) low = middle;
            else high = middle - 1;
        }

        return low;
    }
}
