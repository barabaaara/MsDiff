namespace MsDiff.Core.Diff;

/// <summary>似ているもの同士を、順番が入れ替わらないように組にする。点数の合計が最も高くなる組み合わせを選ぶ。</summary>
public static class MonotonicPairing
{
    private enum Step : byte
    {
        SkipLeft,
        SkipRight,
        Pair,
    }

    /// <param name="getScore">似ている度合い（0から1）を返す処理。</param>
    /// <param name="threshold">この値に満たないものは組にしない。</param>
    public static List<(int Left, int Right)> Find(int leftCount, int rightCount, Func<int, int, double> getScore, double threshold)
    {
        var best = new double[rightCount + 1];
        var steps = new Step[leftCount, rightCount];

        for (var i = leftCount - 1; i >= 0; i--)
        {
            double diagonal = 0; // best[i + 1, j + 1]
            for (var j = rightCount - 1; j >= 0; j--)
            {
                var below = best[j]; // best[i + 1, j]
                var value = below;
                var step = Step.SkipLeft;
                if (best[j + 1] > value)
                {
                    value = best[j + 1];
                    step = Step.SkipRight;
                }

                var score = getScore(i, j);
                if (score >= threshold && diagonal + score >= value) // 同点なら、位置の近い組を選ぶ。残りも組にしやすい
                {
                    value = diagonal + score;
                    step = Step.Pair;
                }

                steps[i, j] = step;
                best[j] = value;
                diagonal = below;
            }

            best[rightCount] = 0;
        }

        var pairs = new List<(int, int)>();
        for (int i = 0, j = 0; i < leftCount && j < rightCount;)
        {
            switch (steps[i, j])
            {
                case Step.Pair:
                    pairs.Add((i++, j++));
                    break;
                case Step.SkipLeft:
                    i++;
                    break;
                default:
                    j++;
                    break;
            }
        }

        return pairs;
    }
}
