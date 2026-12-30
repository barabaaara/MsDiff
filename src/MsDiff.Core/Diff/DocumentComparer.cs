using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>段落と表の行を1つの並びとして比べる。Wordでは文書全体、PowerPointでは図形1組に使う。</summary>
public sealed class DocumentComparer : IAlignmentSource
{
    /// <summary>この度合い以上似ている項目同士を「変更」の組にする。</summary>
    private const double Threshold = 0.5;

    private readonly IReadOnlyList<DocItem> _left;
    private readonly IReadOnlyList<DocItem> _right;
    private readonly CellComparer _comparer;
    private readonly CompareOptions _options;
    private readonly CancellationToken _cancel;
    private readonly bool _pairsRewritten;

    private DocumentComparer(IReadOnlyList<DocItem> left, IReadOnlyList<DocItem> right, CompareOptions options, bool pairsRewritten, CancellationToken cancel)
    {
        (_left, _right, _options, _pairsRewritten, _cancel) = (left, right, options, pairsRewritten, cancel);
        _comparer = new CellComparer(options);
    }

    /// <summary>Wordの文書2つを比べる。</summary>
    public static DocumentComparison Compare(Document left, Document right, CompareOptions options, CancellationToken cancel = default)
    {
        var (rows, differences, isApproximate) = Align(left.Items, right.Items, options, pairsRewritten: false, cancel);
        var comparer = new CellComparer(options);
        return new DocumentComparison(left, right, rows, [.. differences], isApproximate, row => Match(left.Items[row.Left], right.Items[row.Right], comparer));
    }

    /// <summary>左右の項目を揃える。結果の番号は、渡した並びの中での位置。</summary>
    /// <param name="pairsRewritten">同じ場所にある段落は、似ていなくても、削除と追加ではなく書き換えとみなすか。</param>
    internal static (AlignedItem[] Rows, List<Difference> Differences, bool IsApproximate) Align(
        IReadOnlyList<DocItem> left, IReadOnlyList<DocItem> right, CompareOptions options, bool pairsRewritten, CancellationToken cancel)
    {
        var comparer = new DocumentComparer(left, right, options, pairsRewritten, cancel);
        var alignment = SequenceAligner.Align(comparer.CreateHashes(left), comparer.CreateHashes(right), cancel);
        var (rows, differences) = new AlignmentBuilder(comparer, Threshold, cancel).Build(alignment.RightOfLeft);
        return (rows, differences, alignment.IsApproximate);
    }

    private ulong[] CreateHashes(IReadOnlyList<DocItem> items)
    {
        var hashes = new ulong[items.Count];
        for (var i = 0; i < hashes.Length; i++)
        {
            if ((i & 1023) == 0) _cancel.ThrowIfCancellationRequested();
            hashes[i] = GetHash(items[i], _comparer);
        }

        return hashes;
    }

    internal static ulong GetHash(DocItem item, CellComparer comparer)
    {
        var hash = (ulong)item.Kind + 1;
        foreach (var cell in item.Cells) hash = CellComparer.Mix(hash ^ comparer.GetHash(cell.Text));
        return hash;
    }

    public int LeftCount => _left.Count;
    public int RightCount => _right.Count;

    public double GetSimilarity(int left, int right)
    {
        var (l, r) = (_left[left], _right[right]);
        if (l.Kind != r.Kind) return 0;
        switch (l.Kind)
        {
            case DocItemKind.Paragraph:
                return _comparer.GetSentenceSimilarity(l.Cells[0].Text, r.Cells[0].Text);
            case DocItemKind.Label:
                return _comparer.AreEqual(l.Cells[0].Text, r.Cells[0].Text) ? 1 : 0;
            default:
                return GetRowSimilarity(l, r);
        }
    }

    /// <summary>表の行の似ている度合い。空のセルは数えない。</summary>
    private double GetRowSimilarity(DocItem left, DocItem right)
    {
        var score = new RowScore();
        int i = 0, j = 0;
        foreach (var (l, r) in MatchCells(left, right, _comparer).Append((left.Cells.Count, right.Cells.Count)))
        {
            for (; i < l; i++) AddLeft(left.Cells[i].Text);
            for (; j < r; j++) AddRight(right.Cells[j].Text);
            if (l == left.Cells.Count) break;

            var (leftText, rightText) = (left.Cells[i++].Text, right.Cells[j++].Text);
            if (leftText.Length > 0 && rightText.Length > 0)
                score.AddPair(_comparer.GetSimilarity(leftText, rightText), RowScore.GetWeight(leftText.Length), RowScore.GetWeight(rightText.Length));
            else
            {
                AddLeft(leftText);
                AddRight(rightText);
            }
        }

        return score.Value;

        void AddLeft(string text)
        {
            if (text.Length > 0) score.AddLeft(RowScore.GetWeight(text.Length));
        }

        void AddRight(string text)
        {
            if (text.Length > 0) score.AddRight(RowScore.GetWeight(text.Length));
        }
    }

    /// <summary>表の行の中身を消した場合や、セルが2つ以下の行を書き換えた場合は、1つの変更として見せる。</summary>
    public bool IsRewrite(int left, int right)
    {
        var (l, r) = (_left[left], _right[right]);
        if (_pairsRewritten && l.Kind == DocItemKind.Paragraph && r.Kind == DocItemKind.Paragraph) return true;
        return l.Kind == DocItemKind.TableRow && r.Kind == DocItemKind.TableRow && l.Cells.Count == r.Cells.Count
            && (l.Cells.Count <= 2 || l.IsBlank != r.IsBlank);
    }

    public int FindFirstChange(int left, int right)
    {
        var match = Match(_left[left], _right[right], _comparer);
        var changed = match.GetChanged(Side.Right) is { Length: > 0 } added ? added : match.GetChanged(Side.Left);
        return changed.Length > 0 ? changed[0] : -1;
    }

    /// <summary>組になった項目の、セルの対応を求める。</summary>
    internal static CellMatch Match(DocItem left, DocItem right, CellComparer comparer) => new(
        [.. MatchCells(left, right, comparer).Select(p => (p.Left, p.Right, comparer.AreEqual(left.Cells[p.Left].Text, right.Cells[p.Right].Text)))],
        left.Cells.Count, right.Cells.Count);

    /// <summary>セルの対応。数が同じなら同じ位置同士、違えば（列の追加・削除があれば）似ているもの同士を組にする。</summary>
    private static IEnumerable<(int Left, int Right)> MatchCells(DocItem left, DocItem right, CellComparer comparer) => left.Cells.Count == right.Cells.Count
        ? Enumerable.Range(0, left.Cells.Count).Select(i => (i, i))
        : MonotonicPairing.Find(left.Cells.Count, right.Cells.Count, (i, j) => comparer.GetSimilarity(left.Cells[i].Text, right.Cells[j].Text), Threshold);

    /// <summary>段落は先頭の文字、表の行は最初のセルを使って対応付ける。</summary>
    public int[] AlignByKey(int l0, int l1, int r0, int r1) => SequenceAligner.Align(CreateKeys(_left, l0, l1), CreateKeys(_right, r0, r1), _cancel).RightOfLeft;

    private ulong[] CreateKeys(IReadOnlyList<DocItem> items, int start, int end)
    {
        const int length = 12;
        var keys = new ulong[end - start];
        for (var i = start; i < end; i++)
        {
            var text = items[i].Cells[0].Text;
            keys[i - start] = _comparer.GetHash(text.Length > length ? text[..length] : text) + (ulong)items[i].Kind;
        }

        return keys;
    }

    /// <summary>空白と改行の違いを無視するときは、空の段落の増減も差分に数えない。</summary>
    public bool IsIgnorable(Side side, int index) =>
        _options.IgnoreWhitespace && (side == Side.Left ? _left : _right)[index] is { Kind: DocItemKind.Paragraph, IsBlank: true };
}
