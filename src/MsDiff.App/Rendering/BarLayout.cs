namespace MsDiff.App.Rendering;

/// <summary>スクロールバーに付ける印。位置と長さは、内容全体の中での値。</summary>
/// <param name="Target">押したときに移動する差分の番号。</param>
/// <param name="IsStrong">濃く表示するか。</param>
public readonly record struct BarMark(double Start, double Length, int Target, bool IsStrong = true);

/// <summary>重なりをまとめた、描くための印。位置はバーの中のピクセル。</summary>
public readonly record struct BarRun(double Start, double Length, bool IsStrong);

/// <summary>印付きスクロールバーの、つまみと印の位置を計算する。</summary>
public sealed class BarLayout
{
    /// <summary>印の最低の太さ。</summary>
    private const double MinMark = 3;

    private const double MinThumb = 24;

    /// <summary>この距離までなら、印を押したとみなす。</summary>
    private const double HitDistance = 4;

    private readonly BarMark[] _marks;

    public BarLayout(double track, double content, double viewport, IEnumerable<BarMark> marks)
    {
        Track = track;
        Content = Math.Max(content, 0);
        Viewport = Math.Max(viewport, 0);
        _marks = [.. marks.OrderBy(m => m.Start)];
        Runs = CreateRuns();
    }

    public double Track { get; }
    public double Content { get; }
    public double Viewport { get; }

    /// <summary>スクロールできる最大の量。</summary>
    public double MaxOffset => Math.Max(0, Content - Viewport);

    public IReadOnlyList<BarRun> Runs { get; }

    public double ThumbLength => MaxOffset == 0 ? Track : Math.Min(Track, Math.Max(MinThumb, Track * Viewport / Content));

    public double GetThumbStart(double offset) => MaxOffset == 0 ? 0 : (Track - ThumbLength) * Math.Clamp(offset / MaxOffset, 0, 1);

    /// <summary>つまみの位置から、スクロール量を求める。</summary>
    public double GetOffset(double thumbStart)
    {
        var range = Track - ThumbLength;
        return range <= 0 ? 0 : Math.Clamp(thumbStart / range, 0, 1) * MaxOffset;
    }

    /// <summary>押した位置に最も近い印の差分の番号。近くになければ-1。</summary>
    public int HitTest(double position)
    {
        var best = -1;
        var bestDistance = HitDistance;
        foreach (var mark in _marks)
        {
            var (start, length) = Place(mark);
            var distance = position < start ? start - position : position > start + length ? position - start - length : 0;
            if (distance > bestDistance || (distance == bestDistance && best >= 0)) continue;
            best = mark.Target;
            bestDistance = distance;
        }

        return best;
    }

    private (double Start, double Length) Place(BarMark mark)
    {
        var total = Math.Max(Content, Viewport); // 全体が見えているときは、印を行と同じ高さに並べる
        if (total == 0) return (0, 0);
        var length = Math.Max(MinMark, mark.Length / total * Track);
        var start = Math.Clamp(mark.Start / total * Track, 0, Math.Max(0, Track - length));
        return (Math.Round(start), Math.Round(length));
    }

    /// <summary>重なる印を1つにまとめる。差分が何万件あっても、描く数はバーの長さで決まる。</summary>
    private List<BarRun> CreateRuns()
    {
        var runs = new List<BarRun>();
        foreach (var isStrong in new[] { false, true }) // 濃い印を後に描いて上に重ねる
        {
            var first = runs.Count;
            foreach (var mark in _marks)
            {
                if (mark.IsStrong != isStrong || Content == 0) continue;
                var (start, length) = Place(mark);
                if (runs.Count > first && start <= runs[^1].Start + runs[^1].Length)
                    runs[^1] = runs[^1] with { Length = Math.Max(runs[^1].Length, start + length - runs[^1].Start) };
                else runs.Add(new BarRun(start, length, isStrong));
            }
        }

        return runs;
    }
}
