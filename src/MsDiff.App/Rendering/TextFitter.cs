using System.Text;

namespace MsDiff.App.Rendering;

/// <summary>文字列の幅を測り、枠に収まるように切ったり折り返したりする。</summary>
public sealed class TextFitter(Func<int, double> getAdvance)
{
    private readonly Dictionary<string, double> _widths = [];

    /// <summary>大きさ1のときの幅。</summary>
    public double Measure(string text)
    {
        if (_widths.TryGetValue(text, out var width)) return width;
        if (_widths.Count > 50_000) _widths.Clear();
        foreach (var rune in text.EnumerateRunes()) width += getAdvance(rune.Value);
        return _widths[text] = width;
    }

    /// <summary>幅に収まる分だけを、先頭から切り出す。</summary>
    public string Truncate(string text, double width)
    {
        if (Measure(text) <= width) return text;
        double total = 0;
        var length = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            total += getAdvance(rune.Value);
            if (total > width) break;
            length += rune.Utf16SequenceLength;
        }

        return text[..length];
    }

    /// <summary>幅に合わせて折り返す。日本語の表に合わせ、単語ではなく文字の単位で折り返す。</summary>
    public List<string> Wrap(string text, double width, int maxLines)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var line = new StringBuilder();
            double total = 0;
            foreach (var rune in paragraph.EnumerateRunes())
            {
                var advance = getAdvance(rune.Value);
                if (line.Length > 0 && total + advance > width)
                {
                    lines.Add(line.ToString());
                    if (lines.Count >= maxLines) return lines;
                    line.Clear();
                    total = 0;
                }

                line.Append(rune);
                total += advance;
            }

            lines.Add(line.ToString());
            if (lines.Count >= maxLines) return lines;
        }

        return lines;
    }
}
