using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>セルの書式を、詳細欄に出す文にする。</summary>
public static class FormatText
{
    /// <summary>一部の文字の書式を並べる数の上限。</summary>
    private const int MaxRuns = 5;

    /// <summary>名前で示す色。Excelの「標準の色」と、よく使う色。</summary>
    private static readonly Dictionary<uint, string> ColorNames = new()
    {
        [0x000000] = "黒", [0xFFFFFF] = "白", [0x808080] = "灰色", [0xC00000] = "濃い赤", [0xFF0000] = "赤", [0xFFC000] = "オレンジ", [0xFFFF00] = "黄",
        [0x92D050] = "薄い緑", [0x00B050] = "緑", [0x00B0F0] = "薄い青", [0x0070C0] = "青", [0x0000FF] = "青", [0x002060] = "濃い青", [0x7030A0] = "紫",
    };

    public static string GetName(FormatItem item) => item switch
    {
        FormatItem.NumberFormat => "表示形式",
        FormatItem.FontName => "フォント",
        FormatItem.FontSize => "文字の大きさ",
        FormatItem.Bold => "太字",
        FormatItem.Italic => "斜体",
        FormatItem.Underline => "下線",
        FormatItem.Strike => "取り消し線",
        FormatItem.FontColor => "文字の色",
        FormatItem.PartialFont => "一部の文字の書式",
        FormatItem.Fill => "塗りつぶし",
        FormatItem.TopBorder => "罫線（上）",
        FormatItem.BottomBorder => "罫線（下）",
        FormatItem.LeftBorder => "罫線（左）",
        FormatItem.RightBorder => "罫線（右）",
        FormatItem.DiagonalBorder => "罫線（斜め）",
        FormatItem.HorizontalAlignment => "横の位置",
        FormatItem.VerticalAlignment => "縦の位置",
        FormatItem.WrapText => "折り返し",
        FormatItem.Indent => "字下げ",
        FormatItem.Rotation => "文字の角度",
        _ => "縮小して全体を表示",
    };

    /// <param name="text">セルの文字。一部の文字の書式を示すときに使う。</param>
    public static string Describe(FormatItem item, CellFormat format, string text) => item switch
    {
        FormatItem.NumberFormat => format.Style.FormatCode is "General" or "" ? "標準" : format.Style.FormatCode,
        FormatItem.FontName => format.Font.Name.Length > 0 ? format.Font.Name : "指定なし",
        FormatItem.FontSize => $"{format.Font.Size:0.##}ポイント",
        FormatItem.Bold => OnOff(format.Font.Bold),
        FormatItem.Italic => OnOff(format.Font.Italic),
        FormatItem.Underline => OnOff(format.Font.Underline),
        FormatItem.Strike => OnOff(format.Font.Strike),
        FormatItem.FontColor => Describe(format.Font.Color),
        FormatItem.PartialFont => DescribeRuns(format, text),
        FormatItem.Fill => format.Style.Fill is not { Color: not 0 } fill ? "なし" : $"{Describe(fill.Color)}{(fill.Pattern is null ? "" : fill.Pattern == "gradient" ? "（グラデーション）" : "（網かけ）")}",
        FormatItem.TopBorder => Describe(format.Borders.Top),
        FormatItem.BottomBorder => Describe(format.Borders.Bottom),
        FormatItem.LeftBorder => Describe(format.Borders.Left),
        FormatItem.RightBorder => Describe(format.Borders.Right),
        FormatItem.DiagonalBorder => (format.Borders.Falling.Style, format.Borders.Rising.Style) switch
        {
            (LineStyle.None, LineStyle.None) => "なし",
            (_, LineStyle.None) => $"右下がり {Describe(format.Borders.Falling)}",
            (LineStyle.None, _) => $"右上がり {Describe(format.Borders.Rising)}",
            _ => $"両方 {Describe(format.Borders.Falling)}",
        },
        FormatItem.HorizontalAlignment => format.Style.Alignment switch
        {
            CellAlignment.Left => "左",
            CellAlignment.Center => "中央",
            CellAlignment.Right => "右",
            _ => "標準",
        },
        FormatItem.VerticalAlignment => format.Style.VerticalPosition switch
        {
            VerticalPosition.Top => "上",
            VerticalPosition.Center => "中央",
            _ => "下",
        },
        FormatItem.WrapText => OnOff(format.Style.WrapText),
        FormatItem.Indent => $"{format.Style.Indent}段",
        FormatItem.Rotation => format.Style.Rotation switch
        {
            255 => "縦書き",
            > 90 => $"{90 - format.Style.Rotation}度",
            _ => $"{format.Style.Rotation}度",
        },
        _ => OnOff(format.Style.ShrinkToFit),
    };

    private static string OnOff(bool value) => value ? "あり" : "なし";

    private static string Describe(uint color)
    {
        var rgb = color & 0xFFFFFF;
        return ColorNames.TryGetValue(rgb, out var name) ? $"{name}（#{rgb:X6}）" : $"#{rgb:X6}";
    }

    private static string Describe(BorderLine line)
    {
        var name = line.Style switch
        {
            LineStyle.None => "なし",
            LineStyle.Hair => "極細線",
            LineStyle.Dotted => "点線",
            LineStyle.Dashed => "破線",
            LineStyle.DashDot => "一点鎖線",
            LineStyle.DashDotDot => "二点鎖線",
            LineStyle.Thin => "細線",
            LineStyle.Medium => "中太線",
            LineStyle.MediumDashed => "中太の破線",
            LineStyle.MediumDashDot => "中太の一点鎖線",
            LineStyle.MediumDashDotDot => "中太の二点鎖線",
            LineStyle.SlantDashDot => "斜めの一点鎖線",
            LineStyle.Thick => "太線",
            _ => "二重線",
        };
        return line.Style == LineStyle.None || line.Color == CellFont.Black ? name : $"{name}　{Describe(line.Color)}";
    }

    /// <summary>「変更前」取り消し線・赤、のように、セルの書式と違う部分だけを並べる。</summary>
    private static string DescribeRuns(CellFormat format, string text)
    {
        var parts = format.Runs.Where(r => r.Start + r.Length <= text.Length)
            .Select(r => (Text: text.Substring(r.Start, r.Length).Trim(), Differences: DescribeDifferences(r.Font ?? format.Font, format.Style.Font)))
            .Where(r => r.Text.Length > 0 && r.Differences.Length > 0).ToArray();
        if (parts.Length == 0) return "なし";
        return string.Join("、", parts.Take(MaxRuns).Select(r => $"「{r.Text}」{r.Differences}")) + (parts.Length > MaxRuns ? "、ほか" : "");
    }

    private static string DescribeDifferences(CellFont font, CellFont normal)
    {
        var parts = new List<string>();
        Add(font.Strike, normal.Strike, "取り消し線");
        Add(font.Bold, normal.Bold, "太字");
        Add(font.Italic, normal.Italic, "斜体");
        Add(font.Underline, normal.Underline, "下線");
        if (font.Color != normal.Color) parts.Add(Describe(font.Color));
        if (font.Size != normal.Size) parts.Add($"{font.Size:0.##}ポイント");
        if (font.Name != normal.Name && font.Name.Length > 0) parts.Add(font.Name);
        return string.Join("・", parts);

        void Add(bool value, bool normalValue, string name)
        {
            if (value != normalValue) parts.Add(value ? name : $"{name}なし");
        }
    }
}
