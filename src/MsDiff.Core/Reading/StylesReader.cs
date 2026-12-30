using System.Globalization;
using System.Xml;
using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>Excelの書式の一覧（<c>xl/styles.xml</c>）を読む。</summary>
internal sealed class StylesReader
{
    private readonly XmlReader _reader;

    /// <summary>色を読む部品。書式を比べないときはnullで、表示形式と文字の位置だけを読む。</summary>
    private readonly ColorReader? _colors;

    private readonly Dictionary<int, string> _formats = [];
    private readonly List<CellFont> _fonts = [];
    private readonly List<CellFill> _fills = [];
    private readonly List<CellBorders> _borders = [];
    private readonly List<CellStyle> _styles = [];

    private StylesReader(XmlReader reader, ColorReader? colors) => (_reader, _colors) = (reader, colors);

    /// <returns>書式の一覧と、標準フォントの数字1文字の幅（ピクセル）。</returns>
    public static (CellStyle[] Styles, int DigitWidth) Read(OfficePackage package, string? part, ColorReader? colors)
    {
        const int defaultDigitWidth = 7;
        using var reader = part is null ? null : package.OpenPart(part);
        if (reader is null) return ([], defaultDigitWidth);

        var styles = new StylesReader(reader, colors);
        styles.Read();
        return ([.. styles._styles], styles._fonts.Count == 0 ? defaultDigitWidth : EstimateDigitWidth(styles._fonts[0]));
    }

    private void Read()
    {
        while (_reader.Read())
        {
            if (_reader.NodeType != XmlNodeType.Element) continue;
            switch (_reader.LocalName)
            {
                case "numFmt" when _reader.GetAttribute("formatCode") is { } code:
                    _formats.TryAdd(ParseInt("numFmtId", -1), code);
                    break;
                case "fonts":
                    ReadList("font", () => _fonts.Add(ReadFont(_reader, _colors)));
                    break;
                case "fills" when _colors is not null:
                    ReadList("fill", () => _fills.Add(ReadFill(_colors)));
                    break;
                case "borders" when _colors is not null:
                    ReadList("border", () => _borders.Add(ReadBorders(_colors)));
                    break;
                case "cellXfs":
                    ReadList("xf", () => _styles.Add(ReadStyle()));
                    break;
                case "dxfs" or "cellStyleXfs": // 条件付き書式などの定義。中に同じ名前の要素がある
                    _reader.SkipContent();
                    break;
            }
        }
    }

    private void ReadList(string itemName, Action readItem)
    {
        foreach (var name in _reader.ReadElements())
        {
            if (name == itemName) readItem();
        }
    }

    private int ParseInt(string attribute, int fallback) =>
        int.TryParse(_reader.GetAttribute(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    /// <summary>書式の一覧の<c>font</c>か、セルの一部に付いた書式の<c>rPr</c>を読む。</summary>
    public static CellFont ReadFont(XmlReader reader, ColorReader? colors)
    {
        var font = CellFont.Default;
        foreach (var name in reader.ReadElements())
        {
            var value = reader.GetAttribute("val");
            font = name switch
            {
                "name" or "rFont" => font with { Name = value ?? "" },
                "sz" when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) => font with { Size = size },
                "b" => font with { Bold = reader.IsOn() },
                "i" => font with { Italic = reader.IsOn() },
                "strike" => font with { Strike = reader.IsOn() },
                "u" => font with { Underline = value != "none" },
                "color" when colors is not null => font with { Color = colors.Read(reader, CellFont.Black) },
                _ => font,
            };
        }

        return font;
    }

    private CellFill ReadFill(ColorReader colors)
    {
        string? pattern = null;
        uint foreground = 0, background = 0;
        foreach (var name in _reader.ReadElements())
        {
            switch (name)
            {
                case "patternFill":
                    pattern = _reader.GetAttribute("patternType");
                    break;
                case "gradientFill":
                    pattern = "gradient";
                    break;
                case "fgColor":
                    foreground = colors.Read(_reader, CellFont.Black);
                    break;
                case "bgColor":
                    background = colors.Read(_reader, 0xFFFFFFFF);
                    break;
                case "color": // グラデーションの途中の色。両端の間の色で代表する
                    if (foreground == 0) foreground = colors.Read(_reader, CellFont.Black);
                    else background = colors.Read(_reader, CellFont.Black);
                    break;
            }
        }

        if (pattern is null or "none") return default;
        if (foreground == 0) foreground = CellFont.Black;
        if (pattern == "solid") return new CellFill(foreground, null);
        return new CellFill(Mix(background == 0 ? 0xFFFFFFFF : background, foreground, GetDensity(pattern)), pattern);
    }

    /// <summary>網かけを1色で見せるときの、模様の色の割合。</summary>
    private static double GetDensity(string pattern) => pattern switch
    {
        "darkGray" => 0.75,
        "mediumGray" or "gradient" => 0.5,
        "lightGray" => 0.25,
        "gray125" => 0.125,
        "gray0625" => 0.0625,
        _ when pattern.StartsWith("dark", StringComparison.Ordinal) => 0.5,
        _ => 0.25,
    };

    private static uint Mix(uint from, uint to, double ratio)
    {
        uint result = 0xFF;
        for (var shift = 16; shift >= 0; shift -= 8)
        {
            double a = from >> shift & 0xFF, b = to >> shift & 0xFF;
            result = result << 8 | (uint)Math.Round(a + (b - a) * ratio);
        }

        return result;
    }

    private CellBorders ReadBorders(ColorReader colors)
    {
        bool isRising = _reader.GetAttribute("diagonalUp") is "1" or "true", isFalling = _reader.GetAttribute("diagonalDown") is "1" or "true";
        var borders = CellBorders.None;
        foreach (var name in _reader.ReadElements())
        {
            borders = name switch
            {
                "left" or "start" => borders with { Left = ReadLine(colors) },
                "right" or "end" => borders with { Right = ReadLine(colors) },
                "top" => borders with { Top = ReadLine(colors) },
                "bottom" => borders with { Bottom = ReadLine(colors) },
                "diagonal" when ReadLine(colors) is var line => borders with { Rising = isRising ? line : default, Falling = isFalling ? line : default },
                _ => borders,
            };
        }

        return borders == CellBorders.None ? CellBorders.None : borders;
    }

    private BorderLine ReadLine(ColorReader colors)
    {
        var style = _reader.GetAttribute("style");
        if (!Enum.TryParse<LineStyle>(style, ignoreCase: true, out var line) || line == LineStyle.None) return default;
        var color = CellFont.Black;
        foreach (var name in _reader.ReadElements())
        {
            if (name == "color") color = colors.Read(_reader, CellFont.Black);
        }

        return new BorderLine(line, color);
    }

    private CellStyle ReadStyle()
    {
        var id = ParseInt("numFmtId", 0);
        var style = new CellStyle(_formats.GetValueOrDefault(id) ?? BuiltInFormats.Get(id), CellAlignment.General, false);
        if (_colors is not null)
        {
            style = style with
            {
                Font = Get(_fonts, "fontId", CellFont.Default),
                Fill = Get(_fills, "fillId", default),
                Borders = Get(_borders, "borderId", CellBorders.None),
            };
        }

        foreach (var name in _reader.ReadElements())
        {
            if (name == "alignment") style = ReadAlignment(style);
        }

        return style;

        T Get<T>(List<T> items, string attribute, T fallback) => ParseInt(attribute, 0) is var i && (uint)i < (uint)items.Count ? items[i] : fallback;
    }

    private CellStyle ReadAlignment(CellStyle style)
    {
        style = style with
        {
            WrapText = _reader.GetAttribute("wrapText") is "1" or "true",
            Alignment = _reader.GetAttribute("horizontal") switch
            {
                "left" or "justify" or "distributed" or "fill" => CellAlignment.Left,
                "center" or "centerContinuous" => CellAlignment.Center,
                "right" => CellAlignment.Right,
                _ => CellAlignment.General,
            },
        };
        return _colors is null ? style : style with
        {
            VerticalPosition = _reader.GetAttribute("vertical") switch
            {
                "top" => VerticalPosition.Top,
                "center" or "justify" or "distributed" => VerticalPosition.Center,
                _ => VerticalPosition.Bottom,
            },
            Indent = ParseInt("indent", 0),
            Rotation = ParseInt("textRotation", 0),
            ShrinkToFit = _reader.GetAttribute("shrinkToFit") is "1" or "true",
        };
    }

    /// <summary>列幅の単位になる、数字1文字の幅を見積もる。</summary>
    private static int EstimateDigitWidth(CellFont font)
    {
        // 11ポイントのCalibriは7ピクセル、游ゴシックやＭＳ Ｐゴシックは8ピクセルになる
        var ratio = font.Name.StartsWith("Calibri", StringComparison.OrdinalIgnoreCase) || font.Name.StartsWith("Aptos", StringComparison.OrdinalIgnoreCase) ? 0.49 : 0.545;
        return Math.Max(1, (int)Math.Round(font.Size * 96 / 72 * ratio));
    }
}
