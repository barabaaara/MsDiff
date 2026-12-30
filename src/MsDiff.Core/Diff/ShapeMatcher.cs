namespace MsDiff.Core.Diff;

/// <summary>対応付ける図形の情報。</summary>
/// <param name="Hash">中身の要約値。</param>
internal readonly record struct ShapeKey(string Name, string Text, ulong Hash);

/// <summary>
/// 図形同士を対応付ける。重なりの順番を変えただけで差分にならないように、順番が入れ替わる組も認める。
/// </summary>
internal static class ShapeMatcher
{
    /// <returns>右の図形それぞれに対応する、左の図形の番号。なければ-1。</returns>
    public static int[] Match(IReadOnlyList<ShapeKey> left, IReadOnlyList<ShapeKey> right, CellComparer comparer)
    {
        var leftOfRight = new int[right.Count];
        Array.Fill(leftOfRight, -1);
        var isUsed = new bool[left.Count];
        PairBy(s => (s.Hash, s.Name));
        PairBy(s => (s.Hash, ""));
        PairBy(s => (0, s.Name));

        // 名前も文字も違うものは、似ているもの同士を組にする
        const double threshold = 0.5;
        var restLeft = Enumerable.Range(0, left.Count).Where(i => !isUsed[i]).ToArray();
        var restRight = Enumerable.Range(0, right.Count).Where(i => leftOfRight[i] < 0).ToArray();
        if ((long)restLeft.Length * restRight.Length <= 10_000)
        {
            foreach (var (l, r) in MonotonicPairing.Find(restLeft.Length, restRight.Length,
                (i, j) => comparer.GetSentenceSimilarity(left[restLeft[i]].Text, right[restRight[j]].Text), threshold)) Pair(restLeft[l], restRight[r]);
        }

        return leftOfRight;

        // 同じ条件の図形がいくつもあるときは、前から順に組にする
        void PairBy(Func<ShapeKey, (ulong, string)> getKey)
        {
            var candidates = new Dictionary<(ulong, string), Queue<int>>();
            for (var l = 0; l < left.Count; l++)
            {
                if (isUsed[l]) continue;
                var key = getKey(left[l]);
                if (!candidates.TryGetValue(key, out var queue)) candidates[key] = queue = new Queue<int>();
                queue.Enqueue(l);
            }

            for (var r = 0; r < right.Count; r++)
            {
                if (leftOfRight[r] < 0 && candidates.TryGetValue(getKey(right[r]), out var queue) && queue.TryDequeue(out var l)) Pair(l, r);
            }
        }

        void Pair(int l, int r)
        {
            leftOfRight[r] = l;
            isUsed[l] = true;
        }
    }
}
