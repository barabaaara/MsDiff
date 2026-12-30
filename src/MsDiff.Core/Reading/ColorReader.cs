using System.Globalization;
using System.Xml;

namespace MsDiff.Core.Reading;

/// <summary>Excelの色の指定（RGB、テーマの色、番号）を、画面に出す色（0xAARRGGBB）にする。</summary>
internal sealed class ColorReader
{
    /// <summary>番号で指定する色の、標準の内容（8から63）。0から7は、8から15と同じ。</summary>
    private static readonly uint[] StandardColors =
    [
        0x000000, 0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0xFF00FF, 0x00FFFF, 0x800000, 0x008000, 0x000080, 0x808000, 0x800080, 0x008080, 0xC0C0C0, 0x808080,
        0x9999FF, 0x993366, 0xFFFFCC, 0xCCFFFF, 0x660066, 0xFF8080, 0x0066CC, 0xCCCCFF, 0x000080, 0xFF00FF, 0xFFFF00, 0x00FFFF, 0x800080, 0x800000, 0x008080, 0x0000FF,
        0x00CCFF, 0xCCFFFF, 0xCCFFCC, 0xFFFF99, 0x99CCFF, 0xFF99CC, 0xCC99FF, 0xFFCC99, 0x3366FF, 0x33CCCC, 0x99CC00, 0xFFCC00, 0xFF9900, 0xFF6600, 0x666699, 0x969696,
        0x003366, 0x339966, 0x003300, 0x333300, 0x993300, 0x993366, 0x333399, 0x333333,
    ];

    /// <summary>テーマの色の標準の内容。背景1、文字1、背景2、文字2、アクセント1から6、リンク、表示済みのリンクの順。</summary>
    private static readonly uint[] StandardTheme =
        [0xFFFFFF, 0x000000, 0xE7E6E6, 0x44546A, 0x4472C4, 0xED7D31, 0xA5A5A5, 0xFFC000, 0x5B9BD5, 0x70AD47, 0x0563C1, 0x954F72];

    private readonly uint[] _theme = [.. StandardTheme];
    private readonly uint[] _indexed = [.. StandardColors];

    /// <param name="styles">ファイル独自の色の一覧がある部品。</param>
    public static ColorReader Create(OfficePackage package, string? theme, string? styles)
    {
        var colors = new ColorReader();
        using (var reader = theme is null ? null : package.OpenPart(theme)) colors.ReadTheme(reader);
        using (var reader = styles is null ? null : package.OpenPart(styles)) colors.ReadIndexedColors(reader);
        return colors;
    }

    private void ReadTheme(XmlReader? reader)
    {
        while (reader?.Read() == true)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "clrScheme") continue;
            var target = -1;
            foreach (var name in reader.ReadElements())
            {
                var index = Array.IndexOf(["lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink"], name);
                if (index >= 0) target = index;
                else if (target >= 0 && ParseHex(reader.GetAttribute(name == "sysClr" ? "lastClr" : "val")) is { } color) _theme[target] = color;
            }

            return;
        }
    }

    private void ReadIndexedColors(XmlReader? reader)
    {
        while (reader?.Read() == true)
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "indexedColors") continue;
            var index = 0;
            foreach (var name in reader.ReadElements())
            {
                if (name != "rgbColor") continue;
                if (index >= 8 && index - 8 < _indexed.Length && ParseHex(reader.GetAttribute("rgb")) is { } color) _indexed[index - 8] = color;
                index++;
            }

            return;
        }
    }

    private static uint? ParseHex(string? text) =>
        text is { Length: 6 or 8 } && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value & 0xFFFFFF : null;

    /// <summary>色の要素（<c>color</c>、<c>fgColor</c> など）を読む。</summary>
    /// <param name="automatic">「自動」のときの色。</param>
    public uint Read(XmlReader reader, uint automatic)
    {
        if ((ParseHex(reader.GetAttribute("rgb")) ?? FindThemeColor(Parse("theme")) ?? FindIndexedColor(Parse("indexed"))) is not { } color) return automatic;
        return 0xFF000000 | (double.TryParse(reader.GetAttribute("tint"), NumberStyles.Float, CultureInfo.InvariantCulture, out var tint) && tint != 0 ? ApplyTint(color, tint) : color);

        int Parse(string attribute) => int.TryParse(reader.GetAttribute(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : -1;
    }

    private uint? FindThemeColor(int index) => (uint)index < (uint)_theme.Length ? _theme[index] : null;

    /// <summary>番号で指定する色。64（ウィンドウの文字の色）は「自動」とみなし、nullを返す。</summary>
    private uint? FindIndexedColor(int index) => index switch
    {
        >= 0 and < 8 => _indexed[index],
        >= 8 and < 64 => _indexed[index - 8],
        65 => 0xFFFFFF, // ウィンドウの背景の色
        _ => null,
    };

    /// <summary>色を明るくする（0から1）か、暗くする（-1から0）。Excelと同じく、色合いを保って明るさだけを変える。</summary>
    private static uint ApplyTint(uint color, double tint)
    {
        double r = (color >> 16 & 0xFF) / 255.0, g = (color >> 8 & 0xFF) / 255.0, b = (color & 0xFF) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), range = max - min;
        var lightness = (max + min) / 2;
        var saturation = range == 0 ? 0 : lightness < 0.5 ? range / (max + min) : range / (2 - max - min);
        var hue = range == 0 ? 0 : max == r ? (g - b) / range : max == g ? 2 + (b - r) / range : 4 + (r - g) / range;

        lightness = Math.Clamp(tint < 0 ? lightness * (1 + tint) : lightness * (1 - tint) + tint, 0, 1);
        var high = lightness < 0.5 ? lightness * (1 + saturation) : lightness + saturation - lightness * saturation;
        var low = 2 * lightness - high;
        return ToByte(hue + 2) << 16 | ToByte(hue) << 8 | ToByte(hue - 2);

        uint ToByte(double position)
        {
            position = (position % 6 + 6) % 6;
            var value = position < 1 ? low + (high - low) * position : position < 3 ? high : position < 4 ? low + (high - low) * (4 - position) : low;
            return (uint)Math.Round(Math.Clamp(value, 0, 1) * 255);
        }
    }
}
