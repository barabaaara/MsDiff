namespace MsDiff.Core.Diff;

/// <summary>2つの並びを対応付けた結果。</summary>
/// <param name="RightOfLeft">左の各要素に対応する右の番号。対応がなければ-1。</param>
/// <param name="IsApproximate">計算量の上限に達して、途中で打ち切ったか。</param>
public readonly record struct Alignment(int[] RightOfLeft, bool IsApproximate);

/// <summary>
/// 2つの並びの中で、同じ値のもの同士を順番を保って対応付ける（Myers法の省メモリ版）。
/// 値には、行や段落の内容から作った要約値（ハッシュ値）を渡す。
/// </summary>
public static class SequenceAligner
{
    /// <summary>計算量の上限。これを超えたら、残りは対応なしとして返す。</summary>
    public const long DefaultStepLimit = 200_000_000;

    public static Alignment Align(ulong[] left, ulong[] right, CancellationToken cancel = default, long stepLimit = DefaultStepLimit)
    {
        var result = new int[left.Length];
        Array.Fill(result, -1);

        // 先頭と末尾の同じ部分を除く
        var start = 0;
        while (start < left.Length && start < right.Length && left[start] == right[start])
        {
            result[start] = start;
            start++;
        }

        int leftEnd = left.Length, rightEnd = right.Length;
        while (leftEnd > start && rightEnd > start && left[leftEnd - 1] == right[rightEnd - 1]) result[--leftEnd] = --rightEnd;

        // 相手側にまったく出てこない値は対応しようがないので、先に除いて計算を減らす
        var leftIndexes = Common(left, start, leftEnd, right, start, rightEnd);
        var rightIndexes = Common(right, start, rightEnd, left, start, leftEnd);
        if (leftIndexes.Length == 0 || rightIndexes.Length == 0) return new Alignment(result, false);

        var search = new Search(left, leftIndexes, right, rightIndexes, result, stepLimit, cancel);
        return new Alignment(result, !search.Run());
    }

    private static int[] Common(ulong[] items, int start, int end, ulong[] others, int otherStart, int otherEnd)
    {
        var known = new HashSet<ulong>(otherEnd - otherStart);
        for (var i = otherStart; i < otherEnd; i++) known.Add(others[i]);

        var found = new List<int>(end - start);
        for (var i = start; i < end; i++)
        {
            if (known.Contains(items[i])) found.Add(i);
        }

        return [.. found];
    }

    /// <summary>中間点を探して前後に分ける処理を、分けられなくなるまで繰り返す。</summary>
    private sealed class Search
    {
        private readonly ulong[] _a;
        private readonly ulong[] _b;
        private readonly int[] _leftIndexes;
        private readonly int[] _rightIndexes;
        private readonly int[] _result;
        private readonly int[] _forward;
        private readonly int[] _backward;
        private readonly long _stepLimit;
        private readonly CancellationToken _cancel;
        private long _steps;

        public Search(ulong[] left, int[] leftIndexes, ulong[] right, int[] rightIndexes, int[] result, long stepLimit, CancellationToken cancel)
        {
            _a = Array.ConvertAll(leftIndexes, i => left[i]);
            _b = Array.ConvertAll(rightIndexes, i => right[i]);
            _leftIndexes = leftIndexes;
            _rightIndexes = rightIndexes;
            _result = result;
            _stepLimit = stepLimit;
            _cancel = cancel;

            var size = (_a.Length + _b.Length + 1) / 2 * 2 + 5;
            _forward = new int[size];
            _backward = new int[size];
        }

        /// <summary>最後まで計算できたらtrue、上限に達して打ち切ったらfalse。</summary>
        public bool Run()
        {
            var ranges = new Stack<(int A0, int A1, int B0, int B1)>();
            ranges.Push((0, _a.Length, 0, _b.Length));

            while (ranges.TryPop(out var range))
            {
                var (a0, a1, b0, b1) = range;
                while (a0 < a1 && b0 < b1 && _a[a0] == _b[b0]) Match(a0++, b0++);
                while (a0 < a1 && b0 < b1 && _a[a1 - 1] == _b[b1 - 1]) Match(--a1, --b1);
                if (a0 == a1 || b0 == b1) continue;

                if (!TrySplit(a0, a1, b0, b1, out var x, out var y))
                {
                    if (_steps > _stepLimit) return false;
                    continue; // 共通するものがない
                }

                ranges.Push((a0, a0 + x, b0, b0 + y));
                ranges.Push((a0 + x, a1, b0 + y, b1));
            }

            return true;
        }

        private void Match(int a, int b) => _result[_leftIndexes[a]] = _rightIndexes[b];

        /// <summary>前からと後ろからの探索がぶつかる点を探す。</summary>
        private bool TrySplit(int a0, int a1, int b0, int b1, out int splitX, out int splitY)
        {
            int n = a1 - a0, m = b1 - b0;
            var maxD = (n + m + 1) / 2;
            var origin = maxD + 1;
            var delta = n - m;
            var isOdd = (delta & 1) != 0;
            int forwardStart = 0, forwardEnd = 0, backwardStart = 0, backwardEnd = 0;

            for (var d = 0; d < maxD; d++)
            {
                _cancel.ThrowIfCancellationRequested();
                _forward[origin - d - 1] = _backward[origin - d - 1] = -1;
                _forward[origin + d + 1] = _backward[origin + d + 1] = d == 0 ? 0 : -1;

                for (var k = -d + forwardStart; k <= d - forwardEnd; k += 2)
                {
                    var x = Next(_forward, origin + k, k, d);
                    var y = x - k;
                    var from = x;
                    while (x < n && y < m && _a[a0 + x] == _b[b0 + y])
                    {
                        x++;
                        y++;
                    }

                    _forward[origin + k] = x;
                    _steps += x - from + 1;
                    if (x > n) forwardEnd += 2;
                    else if (y > m) forwardStart += 2;
                    else if (isOdd && Math.Abs(delta - k) <= d - 1)
                    {
                        var other = _backward[origin + delta - k];
                        if (other != -1 && x >= n - other) return Found(x, y, n, m, out splitX, out splitY);
                    }
                }

                for (var k = -d + backwardStart; k <= d - backwardEnd; k += 2)
                {
                    var x = Next(_backward, origin + k, k, d);
                    var y = x - k;
                    var from = x;
                    while (x < n && y < m && _a[a1 - x - 1] == _b[b1 - y - 1])
                    {
                        x++;
                        y++;
                    }

                    _backward[origin + k] = x;
                    _steps += x - from + 1;
                    if (x > n) backwardEnd += 2;
                    else if (y > m) backwardStart += 2;
                    else if (!isOdd && Math.Abs(delta - k) <= d)
                    {
                        var other = _forward[origin + delta - k];
                        if (other != -1 && other >= n - x) return Found(other, other - (delta - k), n, m, out splitX, out splitY);
                    }
                }

                if (_steps > _stepLimit) break;
            }

            splitX = splitY = 0;
            return false;
        }

        private static int Next(int[] reach, int index, int k, int d) =>
            k == -d || (k != d && reach[index - 1] < reach[index + 1]) ? reach[index + 1] : reach[index - 1] + 1;

        private static bool Found(int x, int y, int n, int m, out int splitX, out int splitY)
        {
            splitX = x;
            splitY = y;
            return (x > 0 || y > 0) && (x < n || y < m); // 端では分けたことにならない
        }
    }
}
