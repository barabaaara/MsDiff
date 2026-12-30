using MsDiff.Core.Diff;

namespace MsDiff.App.Rendering;

/// <summary>
/// 文章を幅に合わせて折り返す。英数字の単語の途中では折らず、句読点や閉じ括弧を行の先頭に置かない。
/// 長さは、文字の大きさを1としたときの値で扱う。
/// </summary>
public sealed class LineBreaker(Func<int, double> getAdvance)
{
    /// <summary>タブの位置の間隔。</summary>
    private const double TabWidth = 4;

    /// <summary>行の先頭に置かない文字。</summary>
    private const string NotAtStart = "、。，．・：；？！）］｝」』】〉》〕”’ーぁぃぅぇぉっゃゅょァィゥェォッャュョ々,.:;?!)]}";

    /// <summary>行の末尾に置かない文字。</summary>
    private const string NotAtEnd = "（［｛「『【〈《〔“‘([{";

    /// <summary>1文字の幅。フォントに問い合わせると遅いので覚えておく。まだ調べていない文字は0。</summary>
    private readonly float[] _advances = new float[char.MaxValue + 1];

    /// <summary>文字を1つ進めた後の位置。</summary>
    private double Move(double x, string text, ref int index)
    {
        var c = text[index++];
        if (c == '\t') return (Math.Floor(x / TabWidth + 1e-6) + 1) * TabWidth;
        if (char.IsHighSurrogate(c) && index < text.Length && char.IsLowSurrogate(text[index])) return x + getAdvance(char.ConvertToUtf32(c, text[index++]));
        if (_advances[c] == 0) _advances[c] = (float)getAdvance(c) + float.Epsilon;
        return x + _advances[c];
    }

    /// <summary>行の先頭から、指定した位置までの長さ。</summary>
    public double Measure(string text, int lineStart, int end)
    {
        double x = 0;
        for (var i = lineStart; i < end;) x = Move(x, text, ref i);
        return x;
    }

    /// <summary>指定した範囲を折り返し、各行の範囲を加える。改行の文字は、どの行にも含めない。空の範囲は1行とする。</summary>
    public void Break(string text, int start, int end, double width, List<TextRange> lines)
    {
        while (true)
        {
            var next = text.IndexOf('\n', start, end - start);
            BreakLine(text, start, next < 0 ? end : next, width, lines);
            if (next < 0) return;
            start = next + 1;
        }
    }

    private void BreakLine(string text, int start, int end, double width, List<TextRange> lines)
    {
        while (true)
        {
            double x = 0;
            var next = start;
            while (next < end)
            {
                var index = next;
                x = Move(x, text, ref index);
                if (x > width && next > start) break;
                next = index;
            }

            if (next >= end)
            {
                lines.Add(new TextRange(start, end - start));
                return;
            }

            var split = FindSplit(text, start, next);
            lines.Add(new TextRange(start, split - start));
            start = split;
        }
    }

    /// <summary>はみ出す位置から前に戻って、折ってよい場所を探す。なければ、はみ出す位置で折る。</summary>
    private static int FindSplit(string text, int start, int limit)
    {
        for (var i = limit; i > start; i--)
        {
            if (CanSplit(text[i - 1], text[i])) return i;
        }

        return limit;
    }

    private static bool CanSplit(char before, char after)
    {
        if (char.IsLowSurrogate(after) || after == ' ' || NotAtStart.Contains(after) || NotAtEnd.Contains(before)) return false;
        return !(IsWordCharacter(before) && IsWordCharacter(after));
    }

    private static bool IsWordCharacter(char c) => c is > ' ' and < (char)0x7F;
}
