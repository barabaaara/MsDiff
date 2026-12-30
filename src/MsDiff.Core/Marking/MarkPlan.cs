using MsDiff.Core.Model;

namespace MsDiff.Core.Marking;

/// <summary>色を付ける段落の範囲。</summary>
/// <param name="IncludesShapes">範囲の中の、図形の中の段落にも付けるか。表のセルでは、図形の文字もセルの文字に含めて比べている。</param>
public readonly record struct MarkRange(SourceRange Source, bool IncludesShapes);

/// <summary>片側のファイルの、色を付ける場所。</summary>
/// <param name="Marks">差分ごとの、違いのある段落。この側にないときは空。</param>
/// <param name="AnchorCandidates">この側に違いのない差分の、すぐ前にある項目。近い順に並ぶ。</param>
public sealed record MarkPlan(IReadOnlyList<MarkRange>[] Marks, IReadOnlyDictionary<int, IReadOnlyList<SourceRange>> AnchorCandidates)
{
    /// <summary>この数だけさかのぼっても使える項目がなければ、位置が離れすぎるので諦める。</summary>
    private const int MaxDistance = 40;

    /// <param name="usesAnchors">
    /// 目印を付けるか。PowerPointでは、対応するスライド同士を並べるので使わない。
    /// </param>
    public static MarkPlan Create(DocumentComparison document, Side side, bool usesAnchors)
    {
        var marks = new IReadOnlyList<MarkRange>[document.Differences.Length];
        var anchors = new Dictionary<int, IReadOnlyList<SourceRange>>();
        for (var i = 0; i < marks.Length; i++)
        {
            var difference = document.Differences[i];
            marks[i] = [.. Enumerable.Range(difference.StartRow, difference.RowCount).SelectMany(row => FindChanged(document, side, row))];
            if (usesAnchors && marks[i].Count == 0) anchors[i] = FindCandidates(document, side, difference.StartRow);
        }

        return new MarkPlan(marks, anchors);
    }

    /// <summary>違いのある段落とセルの、元の位置。</summary>
    private static IEnumerable<MarkRange> FindChanged(DocumentComparison document, Side side, int row)
    {
        if (document.GetItem(side, row) is not { } item) return [];
        var cells = document.MatchCells(row) is { } match ? match.GetChanged(side).Select(c => item.Cells[c]) : item.Cells;
        return cells.Where(c => c.Source.Count > 0).Select(c => new MarkRange(c.Source, item.Kind == DocItemKind.TableRow));
    }

    /// <summary>ヘッダーとフッターの差分か。いくつものページに、同じものが出る。</summary>
    public bool IsRepeated(int difference) => Marks[difference] is [var first, ..] && Path.GetFileName(first.Source.Part) is var name
        && (name.StartsWith("header", StringComparison.OrdinalIgnoreCase) || name.StartsWith("footer", StringComparison.OrdinalIgnoreCase));

    private static List<SourceRange> FindCandidates(DocumentComparison document, Side side, int startRow)
    {
        var result = new List<SourceRange>();
        for (var row = startRow; row >= Math.Max(0, startRow - MaxDistance); row--)
        {
            if (document.GetItem(side, row) is not { } item) continue;
            if (item.Kind == DocItemKind.Label && !item.IsInShape) break; // ヘッダーや脚注の始まり。その前は本文なので、位置がつながらない
            if (item.IsInShape) continue;
            result.AddRange(item.Cells.Where(c => c.Source.Count > 0 && !string.IsNullOrWhiteSpace(c.Text)).Select(c => c.Source));
        }

        return result;
    }
}
