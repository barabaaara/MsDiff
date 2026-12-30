using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Marking;

namespace MsDiff.App.Pdf;

/// <summary>PDFの中から、作業用コピーに付けた色を探し、差分の位置を求める。</summary>
public static class MarkFinder
{
    /// <summary>この距離（ポイント）までなら、続いているとみなして1つにまとめる。</summary>
    private const double MergeDistance = 6;

    /// <param name="fills">ページごとの、塗りつぶされた図形。</param>
    /// <param name="isRepeated">ヘッダーのように、同じものがいくつものページに出る差分か。</param>
    public static PageSide Find(IReadOnlyList<PageSize> pages, IReadOnlyList<IReadOnlyList<FilledBox>> fills, MarkResult marks, int differenceCount, Func<int, bool> isRepeated)
    {
        var boxes = new Dictionary<int, List<PageBox>>();
        var anchors = new List<(int Code, PageBox Box)>();
        for (var page = 0; page < fills.Count; page++)
        {
            foreach (var fill in fills[page].OrderBy(f => f.Box.Y).ThenBy(f => f.Box.X))
            {
                if (marks.Colors.FindDifference(fill.Color) is >= 0 and var difference && difference < differenceCount)
                {
                    if (!boxes.TryGetValue(difference, out var list)) boxes[difference] = list = [];
                    list.Add(new PageBox(page, fill.Box));
                }
                else if (marks.Colors.FindAnchorCode(fill.Color) is >= 0 and var code) anchors.Add((code, new PageBox(page, fill.Box)));
            }
        }

        var locations = new MarkLocation?[differenceCount];
        foreach (var (difference, list) in boxes) locations[difference] = CreateLocation(list, isRepeated(difference));
        return new PageSide(pages, locations, FindAnchors(anchors, marks, locations));
    }

    private static MarkLocation CreateLocation(List<PageBox> boxes, bool isRepeated)
    {
        var merged = Merge(boxes);
        var last = isRepeated ? merged[0] : merged.MaxBy(b => (b.Page, b.Box.Bottom));
        return new MarkLocation(merged, new PagePoint(merged[0].Page, merged[0].Box.Y), new PagePoint(last.Page, last.Box.Bottom));
    }

    /// <summary>同じ段落の行など、隣り合う部分を1つにまとめる。</summary>
    private static List<PageBox> Merge(List<PageBox> boxes)
    {
        var result = new List<PageBox>();
        foreach (var box in boxes) // 上から順に並んでいる
        {
            var index = result.FindLastIndex(r => r.Page == box.Page && IsNear(r.Box, box.Box));
            if (index < 0) result.Add(box);
            else result[index] = box with { Box = Union(result[index].Box, box.Box) };
        }

        return result;

        static bool IsNear(Box a, Box b) => a.X <= b.Right + MergeDistance && b.X <= a.Right + MergeDistance && a.Y <= b.Bottom + MergeDistance && b.Y <= a.Bottom + MergeDistance;

        static Box Union(Box a, Box b)
        {
            var (x, y) = (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
            return new Box(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
        }
    }

    // ---- 目印 ----

    private static PagePoint?[] FindAnchors(List<(int Code, PageBox Box)> found, MarkResult marks, MarkLocation?[] locations)
    {
        var bottoms = MatchAnchors(found, marks);
        var result = new PagePoint?[locations.Length];
        foreach (var (difference, anchor) in marks.Anchors)
        {
            result[difference] = anchor.Difference >= 0 ? locations[anchor.Difference]?.End : bottoms.TryGetValue(anchor.Number, out var bottom) ? bottom : null;
        }

        return result;
    }

    /// <summary>
    /// 目印の色は数が少なく、繰り返し使っている。文書の先頭から順に出てくることを利用して、番号を決める。
    /// 戻り値は、番号ごとの、目印を付けた段落の下端。
    /// </summary>
    private static Dictionary<int, PagePoint> MatchAnchors(List<(int Code, PageBox Box)> found, MarkResult marks)
    {
        var result = new Dictionary<int, PagePoint>();
        var count = marks.Anchors.Values.Select(a => a.Number + 1).DefaultIfEmpty(0).Max();
        if (count == 0) return result;

        var groups = new List<(int Code, PageBox Last)>();
        foreach (var (code, box) in found)
        {
            // 同じ色が続くのは、同じ段落の次の行
            if (groups.Count > 0 && groups[^1].Code == code) groups[^1] = (code, box);
            else groups.Add((code, box));
        }

        // 見つからない目印や、たまたま同じ色の図形があっても、ほかの目印がずれないように、差分の計算と同じ方法で対応を求める
        var expected = Enumerable.Range(0, count).Select(n => (ulong)(n % marks.Colors.AnchorCodeCount)).ToArray();
        var matches = SequenceAligner.Align(expected, [.. groups.Select(g => (ulong)g.Code)]).RightOfLeft;
        for (var number = 0; number < count; number++)
        {
            if (matches[number] is >= 0 and var index) result[number] = new PagePoint(groups[index].Last.Page, groups[index].Last.Box.Bottom);
        }

        return result;
    }
}
