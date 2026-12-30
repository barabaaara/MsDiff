namespace MsDiff.Core.Diff;

/// <summary>文字列の中の範囲。</summary>
public readonly record struct TextRange(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>2つの文字列の、違う部分。</summary>
public sealed record TextDifference(IReadOnlyList<TextRange> Left, IReadOnlyList<TextRange> Right);

/// <summary>2つの文字列を比べ、違う文字の範囲を求める。英数字は単語、それ以外は1文字を単位にする。</summary>
public sealed class TextDiffer(CompareOptions options)
{
    /// <summary>これより長い文字列では、先頭と末尾の同じ部分を除いた残り全体を「違う」とする。</summary>
    private const int MaxLength = 10_000;

    private readonly CellComparer _comparer = new(options);

    public TextDifference Compare(string left, string right)
    {
        if (left == right) return new TextDifference([], []);

        var leftTokens = Split(left);
        var rightTokens = Split(right);
        bool[] leftSame, rightSame;
        if (left.Length > MaxLength || right.Length > MaxLength) (leftSame, rightSame) = MatchEnds(leftTokens, rightTokens);
        else (leftSame, rightSame) = Match(leftTokens, rightTokens);
        return new TextDifference(ToRanges(leftTokens, leftSame), ToRanges(rightTokens, rightSame));
    }

    /// <param name="Hash">内容の要約値。違いを無視する文字では0。</param>
    private readonly record struct Token(int Start, int Length, ulong Hash);

    private List<Token> Split(string text)
    {
        var tokens = new List<Token>(text.Length);
        for (var start = 0; start < text.Length;)
        {
            var end = start + (char.IsHighSurrogate(text[start]) && start + 1 < text.Length ? 2 : 1);
            if (!options.IgnoreWhitespace && IsWordCharacter(text[start])) // 空白を無視するときは、単語の区切りも意味を持たない
            {
                while (end < text.Length && IsWordCharacter(text[end])) end++;
            }

            var hash = _comparer.IsIgnored(text[start]) ? 0 : _comparer.GetHash(text[start..end]);
            tokens.Add(new Token(start, end - start, hash));
            start = end;
        }

        return tokens;
    }

    private static bool IsWordCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is >= '０' and <= '９' or >= 'Ａ' and <= 'Ｚ' or >= 'ａ' and <= 'ｚ';

    private static (bool[] Left, bool[] Right) Match(List<Token> left, List<Token> right)
    {
        var leftIndexes = Enumerable.Range(0, left.Count).Where(i => left[i].Hash != 0).ToArray();
        var rightIndexes = Enumerable.Range(0, right.Count).Where(i => right[i].Hash != 0).ToArray();
        var alignment = SequenceAligner.Align(Array.ConvertAll(leftIndexes, i => left[i].Hash), Array.ConvertAll(rightIndexes, i => right[i].Hash)).RightOfLeft;
        JoinSmallGaps(alignment, rightIndexes.Length);

        var leftSame = left.Select(t => t.Hash == 0).ToArray();
        var rightSame = right.Select(t => t.Hash == 0).ToArray();
        for (var i = 0; i < alignment.Length; i++)
        {
            if (alignment[i] < 0) continue;
            leftSame[leftIndexes[i]] = true;
            rightSame[rightIndexes[alignment[i]]] = true;
        }

        return (leftSame, rightSame);
    }

    /// <summary>
    /// 違う部分に挟まれた1文字だけの一致を、違う部分に含める。
    /// 「ログに出力」と「表に登録」の「に」のような偶然の一致で、色が細切れになるのを防ぐ。
    /// </summary>
    private static void JoinSmallGaps(int[] rightOfLeft, int rightCount)
    {
        var isMatchedInRight = new bool[rightCount];
        foreach (var j in rightOfLeft)
        {
            if (j >= 0) isMatchedInRight[j] = true;
        }

        for (var i = 1; i < rightOfLeft.Length - 1; i++)
        {
            var j = rightOfLeft[i];
            if (j <= 0 || j >= rightCount - 1) continue;
            if (rightOfLeft[i - 1] < 0 && rightOfLeft[i + 1] < 0 && !isMatchedInRight[j - 1] && !isMatchedInRight[j + 1]) rightOfLeft[i] = -1;
        }
    }

    private static (bool[] Left, bool[] Right) MatchEnds(List<Token> left, List<Token> right)
    {
        var leftSame = new bool[left.Count];
        var rightSame = new bool[right.Count];
        var start = 0;
        while (start < left.Count && start < right.Count && left[start].Hash == right[start].Hash)
        {
            leftSame[start] = rightSame[start] = true;
            start++;
        }

        for (int i = left.Count - 1, j = right.Count - 1; i >= start && j >= start && left[i].Hash == right[j].Hash; i--, j--)
            leftSame[i] = rightSame[j] = true;
        return (leftSame, rightSame);
    }

    /// <summary>続いた「違う」部分を、1つの範囲にまとめる。</summary>
    private static List<TextRange> ToRanges(List<Token> tokens, bool[] same)
    {
        var ranges = new List<TextRange>();
        for (var i = 0; i < tokens.Count; i++)
        {
            if (same[i]) continue;
            if (ranges.Count > 0 && ranges[^1].End == tokens[i].Start) ranges[^1] = ranges[^1] with { Length = ranges[^1].Length + tokens[i].Length };
            else ranges.Add(new TextRange(tokens[i].Start, tokens[i].Length));
        }

        return ranges;
    }
}
