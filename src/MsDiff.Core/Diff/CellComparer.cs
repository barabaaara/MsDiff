using System.Text;
using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>セルの値を比べる。書式は見ない。</summary>
public sealed class CellComparer(CompareOptions options)
{
    public bool AreEqual(in Cell left, in Cell right)
    {
        if (left.Kind != right.Kind) return false;
        return left.Kind switch
        {
            CellKind.Empty => true,
            CellKind.Number or CellKind.Boolean => left.Number.Equals(right.Number),
            CellKind.Text => AreEqual(left.Text, right.Text),
            _ => left.Text == right.Text,
        };
    }

    public bool AreEqual(string left, string right) =>
        left == right || (options.ChangesText && Normalize(left) == Normalize(right));

    /// <summary>似ている度合い。同じなら1、文字列同士なら共通する文字の割合、それ以外は0。</summary>
    public double GetSimilarity(in Cell left, in Cell right)
    {
        if (AreEqual(left, right)) return 1;
        return left.Kind == CellKind.Text && right.Kind == CellKind.Text
            ? TextSimilarity.Measure(Normalize(left.Text), Normalize(right.Text))
            : 0;
    }

    /// <summary>文章同士の似ている度合い。</summary>
    public double GetSentenceSimilarity(string left, string right) => TextSimilarity.MeasureSentence(Normalize(left), Normalize(right));

    /// <summary>短い文字列（表のセルなど）同士の似ている度合い。</summary>
    public double GetSimilarity(string left, string right) => TextSimilarity.Measure(Normalize(left), Normalize(right));

    /// <summary>値の要約値。<see cref="AreEqual(in Cell, in Cell)"/> が真になる値同士では必ず等しい。</summary>
    public ulong GetHash(in Cell cell)
    {
        var value = cell.Kind switch
        {
            CellKind.Number or CellKind.Boolean => (ulong)BitConverter.DoubleToInt64Bits(cell.Number == 0 ? 0 : cell.Number),
            CellKind.Text => (uint)Normalize(cell.Text).GetHashCode(),
            _ => (uint)cell.Text.GetHashCode(),
        };
        return Mix(value + (ulong)cell.Kind * 0x9E3779B97F4A7C15);
    }

    /// <summary>文字列の要約値。0にはならない。</summary>
    public ulong GetHash(string text) => Mix((uint)Normalize(text).GetHashCode()) | 1;

    /// <summary>設定によって、違いを無視する文字か。</summary>
    public bool IsIgnored(char c) => options.IgnoreWhitespace && char.IsWhiteSpace(c);

    public static ulong Mix(ulong value)
    {
        value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9;
        value = (value ^ (value >> 27)) * 0x94D049BB133111EB;
        return value ^ (value >> 31);
    }

    private string Normalize(string text)
    {
        if (!options.ChangesText) return text;
        if (options.IgnoreWidth) text = NormalizeWidth(text);
        if (options.IgnoreCase) text = text.ToUpperInvariant();
        return options.IgnoreWhitespace ? string.Concat(text.Where(c => !char.IsWhiteSpace(c))) : text;
    }

    private static string NormalizeWidth(string text)
    {
        try
        {
            return text.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException) // 壊れた文字を含む文字列は変換できないので、そのまま比べる
        {
            return text;
        }
    }
}
