using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>並びを揃えるときに、比べる相手（Excelの行、Wordの段落など）ごとに違う処理。番号は、左右それぞれの並びの中での位置。</summary>
internal interface IAlignmentSource
{
    int LeftCount { get; }
    int RightCount { get; }

    /// <summary>似ている度合い（0から1）。組にできないものは0を返す。</summary>
    double GetSimilarity(int left, int right);

    /// <summary>似ていなくても、削除と追加に分けず、1つの変更として見せるか。</summary>
    bool IsRewrite(int left, int right);

    /// <summary>組になった2つを比べ、最も左の違う列（セル）の番号を返す。同じなら-1。</summary>
    int FindFirstChange(int left, int right);

    /// <summary>数が多くて総当たりできない部分を、見分けやすい値で対応付ける。左の各要素に対応する右の番号（範囲の先頭から数える）を返す。</summary>
    int[]? AlignByKey(int l0, int l1, int r0, int r1);

    /// <summary>片側だけにあっても、差分に数えないものか。</summary>
    bool IsIgnorable(Side side, int index);
}

/// <summary>同じもの同士の対応をもとに、揃わなかった部分を似ているもの同士で組にして、左右を揃えた並びと差分の一覧を作る。</summary>
internal sealed class AlignmentBuilder(IAlignmentSource source, double threshold, CancellationToken cancel)
{
    /// <summary>総当たりで組み合わせを調べる上限（左の数 × 右の数）。</summary>
    private const int PairingLimit = 40_000;

    /// <summary>全体で総当たりに使う組み合わせの合計の上限。</summary>
    private const int PairingBudget = 500_000;

    private readonly List<AlignedItem> _rows = new(Math.Max(source.LeftCount, source.RightCount));

    /// <summary>変更された行の、最も左の違う列。</summary>
    private readonly Dictionary<int, int> _firstChanges = [];
    private int _pairingBudget = PairingBudget;

    /// <param name="rightOfLeft">左の各要素に対応する、同じ内容の右の番号。対応がなければ-1。</param>
    public (AlignedItem[] Rows, List<Difference> Differences) Build(int[] rightOfLeft)
    {
        int l = 0, r = 0;
        for (var i = 0; i <= source.LeftCount; i++)
        {
            var j = i == source.LeftCount ? source.RightCount : rightOfLeft[i];
            if (j < 0) continue;
            AddGap(l, i, r, j);
            if (i < source.LeftCount) AddPair(i, j);
            l = i + 1;
            r = j + 1;
        }

        return ([.. _rows], CreateDifferences(_rows, row => _firstChanges[row]));
    }

    /// <summary>揃わなかった部分の中で、似ているもの同士を組にする。</summary>
    private void AddGap(int l0, int l1, int r0, int r1)
    {
        cancel.ThrowIfCancellationRequested();
        if (l0 < l1 && r0 < r1)
        {
            int l = l0, r = r0;
            foreach (var (i, j) in FindPairs(l0, l1, r0, r1))
            {
                AddOneSided(l, i, r, j);
                AddPair(i, j);
                l = i + 1;
                r = j + 1;
            }

            (l0, r0) = (l, r);
        }

        AddOneSided(l0, l1, r0, r1);
    }

    private void AddOneSided(int l0, int l1, int r0, int r1)
    {
        while (l0 < l1 && r0 < r1 && source.IsRewrite(l0, r0)) AddPair(l0++, r0++);

        for (var i = l0; i < l1; i++) _rows.Add(new AlignedItem(i, -1, source.IsIgnorable(Side.Left, i) ? ChangeKind.Same : ChangeKind.Deleted));
        for (var j = r0; j < r1; j++) _rows.Add(new AlignedItem(-1, j, source.IsIgnorable(Side.Right, j) ? ChangeKind.Same : ChangeKind.Added));
    }

    /// <summary>組になった2つを比べて追加する。要約値が偶然同じになる場合に備え、同じはずのものも必ず比べる。</summary>
    private void AddPair(int left, int right)
    {
        var first = source.FindFirstChange(left, right);
        if (first >= 0) _firstChanges[_rows.Count] = first;
        _rows.Add(new AlignedItem(left, right, first >= 0 ? ChangeKind.Modified : ChangeKind.Same));
    }

    private IEnumerable<(int Left, int Right)> FindPairs(int l0, int l1, int r0, int r1)
    {
        var size = (long)(l1 - l0) * (r1 - r0);
        if (size > Math.Min(PairingLimit, _pairingBudget)) return FindPairsByKey(l0, l1, r0, r1);

        _pairingBudget -= (int)size;
        return MonotonicPairing.Find(l1 - l0, r1 - r0, (i, j) => source.GetSimilarity(l0 + i, r0 + j), threshold)
            .Select(p => (l0 + p.Left, r0 + p.Right));
    }

    /// <summary>見分けやすい値で揃えてから、その間を上から順に組にする。</summary>
    private IEnumerable<(int Left, int Right)> FindPairsByKey(int l0, int l1, int r0, int r1)
    {
        if (source.AlignByKey(l0, l1, r0, r1) is not { } rightOfLeft) return PairInOrder(l0, l1, r0, r1);

        var pairs = new List<(int, int)>();
        int l = l0, r = r0;
        for (var i = l0; i <= l1; i++)
        {
            var j = i == l1 ? r1 : rightOfLeft[i - l0] < 0 ? -1 : rightOfLeft[i - l0] + r0;
            if (j < 0 || (i < l1 && source.GetSimilarity(i, j) < threshold)) continue;
            pairs.AddRange(PairInOrder(l, i, r, j));
            if (i < l1) pairs.Add((i, j));
            l = i + 1;
            r = j + 1;
        }

        return pairs;
    }

    private IEnumerable<(int Left, int Right)> PairInOrder(int l0, int l1, int r0, int r1)
    {
        for (; l0 < l1 && r0 < r1; l0++, r0++)
        {
            if (source.GetSimilarity(l0, r0) >= threshold) yield return (l0, r0);
        }
    }

    /// <summary>変更は1行ごとに1件、続いた追加と削除はまとめて1件とする。</summary>
    /// <param name="getFirstChange">変更された行の、最も左の違う列を返す処理。</param>
    /// <param name="getGroup">続いていれば1件にまとめる行に、同じ番号を返す処理。まとめない行では0を返す。</param>
    public static List<Difference> CreateDifferences(IReadOnlyList<AlignedItem> rows, Func<int, int> getFirstChange, Func<int, ulong>? getGroup = null)
    {
        var differences = new List<Difference>();
        for (var start = 0; start < rows.Count;)
        {
            var kind = rows[start].Kind;
            var end = start + 1;
            if (kind == ChangeKind.Modified)
            {
                if (getGroup?.Invoke(start) is > 0 and var group)
                {
                    while (end < rows.Count && rows[end].Kind == kind && getGroup(end) == group) end++;
                }

                differences.Add(new Difference(kind, start, end - start, getFirstChange(start), 0));
            }
            else if (kind != ChangeKind.Same)
            {
                while (end < rows.Count && rows[end].Kind == kind) end++;
                differences.Add(new Difference(kind, start, end - start, 0, 0));
            }

            start = end;
        }

        return differences;
    }
}
