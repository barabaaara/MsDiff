namespace MsDiff.Core.Diff;

/// <summary>2つの文字列がどれくらい似ているかを、0（まったく違う）から1（同じ）で表す。</summary>
public static class TextSimilarity
{
    private const int BucketCount = 256;
    private const int SentenceBucketCount = 1024;

    /// <summary>この長さまでは、文章ではなく語句とみなす。</summary>
    private const int PhraseLength = 8;

    /// <summary>
    /// 共通する文字の割合を求める。順番は見ないので厳密ではないが、
    /// 大量の組み合わせを調べても遅くならない。
    /// </summary>
    public static double Measure(string left, string right)
    {
        if (left == right) return 1;
        if (left.Length == 0 || right.Length == 0) return 0;

        Span<int> counts = stackalloc int[BucketCount];
        counts.Clear();
        foreach (var c in left) counts[Bucket(c)]++;

        var common = 0;
        foreach (var c in right)
        {
            if (counts[Bucket(c)]-- > 0) common++;
        }

        return (double)common / Math.Max(left.Length, right.Length);
    }

    /// <summary>
    /// 文章同士の似ている度合い。続いた2文字の組が、どれだけ共通しているかで求める。
    /// 1文字ずつ数えると、助詞などのよく使う文字のせいで、別の文も似て見えるためである。
    /// 「第1版」と「第2版」のような短い語句は、続いた2文字がほとんど共通しないので、1文字ずつ数える。
    /// </summary>
    public static double MeasureSentence(string left, string right)
    {
        if (left == right) return 1;
        if (left.Length <= PhraseLength && right.Length <= PhraseLength) return Measure(left, right);
        if (left.Length < 2 || right.Length < 2) return 0;

        Span<int> counts = stackalloc int[SentenceBucketCount];
        counts.Clear();
        for (var i = 1; i < left.Length; i++) counts[Bucket(left[i - 1], left[i])]++;

        var common = 0;
        for (var i = 1; i < right.Length; i++)
        {
            if (counts[Bucket(right[i - 1], right[i])]-- > 0) common++;
        }

        return 2.0 * common / (left.Length + right.Length - 2);
    }

    private static int Bucket(char first, char second) => (int)((first * 0x9E3779B1u ^ second * 0x85EBCA77u) >> 22);

    private static int Bucket(char c) => (c ^ (c >> 8)) & (BucketCount - 1);
}
