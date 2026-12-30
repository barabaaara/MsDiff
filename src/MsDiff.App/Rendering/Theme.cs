namespace MsDiff.App.Rendering;

/// <summary>
/// Fluent 2（https://fluent2.microsoft.design/）の、明るいテーマの色。0xAARRGGBBで表す。
/// 値と名前は、公式の定義（@fluentui/tokensのwebLightTheme）に合わせる。
/// </summary>
public static class FluentColors
{
    // 文字とアイコン
    public const uint NeutralForeground1 = 0xFF242424;
    public const uint NeutralForeground2 = 0xFF424242;
    public const uint NeutralForeground3 = 0xFF616161;
    public const uint NeutralForeground4 = 0xFF707070;
    public const uint NeutralForegroundDisabled = 0xFFBDBDBD;
    public const uint NeutralForegroundOnBrand = 0xFFFFFFFF;

    // 背景
    public const uint NeutralBackground1 = 0xFFFFFFFF;
    public const uint NeutralBackground1Hover = 0xFFF5F5F5;
    public const uint NeutralBackground1Pressed = 0xFFE0E0E0;
    public const uint NeutralBackground2 = 0xFFFAFAFA;
    public const uint NeutralBackground3 = 0xFFF5F5F5;
    public const uint NeutralBackground6 = 0xFFE6E6E6;
    public const uint NeutralBackgroundDisabled = 0xFFF0F0F0;
    public const uint SubtleBackground = 0x00FFFFFF;
    public const uint SubtleBackgroundHover = 0xFFF5F5F5;
    public const uint SubtleBackgroundPressed = 0xFFE0E0E0;
    public const uint SubtleBackgroundSelected = 0xFFEBEBEB;

    // 線
    public const uint NeutralStroke1 = 0xFFD1D1D1;
    public const uint NeutralStroke1Hover = 0xFFC7C7C7;
    public const uint NeutralStroke1Pressed = 0xFFB3B3B3;
    public const uint NeutralStroke2 = 0xFFE0E0E0;
    public const uint NeutralStrokeAccessible = 0xFF616161;
    public const uint NeutralStrokeAccessibleHover = 0xFF575757;
    public const uint NeutralStrokeDisabled = 0xFFE0E0E0;
    public const uint StrokeFocus2 = 0xFF000000;

    // 強調する色（ブランドカラー）
    public const uint BrandBackground = 0xFF0F6CBD;
    public const uint BrandBackgroundHover = 0xFF115EA3;
    public const uint BrandBackgroundPressed = 0xFF0C3B5E;
    public const uint CompoundBrandStroke = 0xFF0F6CBD;

    // 注意とエラー
    public const uint StatusWarningBackground1 = 0xFFFFF9F5;
    public const uint StatusWarningBorder1 = 0xFFFDCFB4;
    public const uint StatusWarningForeground3 = 0xFFBC4B09;
    public const uint StatusDangerForeground1 = 0xFFB10E1C;

    public const uint ScrollbarOverlay = 0x80000000;
}

/// <summary>自分で描く部分（比較の内容とスクロールバー）の色。</summary>
public static class Theme
{
    /// <summary>ウィンドウの地の色。この上に、白い領域を並べる。</summary>
    public const uint Canvas = FluentColors.NeutralBackground3;

    public const uint Background = FluentColors.NeutralBackground1;
    public const uint Text = FluentColors.NeutralForeground1;
    public const uint GridLine = FluentColors.NeutralStroke2;

    /// <summary>文書の中の表の線。</summary>
    public const uint TableLine = FluentColors.NeutralStroke1Pressed;

    /// <summary>表の上に置かれた図形の線。</summary>
    public const uint ShapeLine = FluentColors.NeutralStrokeAccessible;

    public const uint Header = FluentColors.NeutralBackground3;
    public const uint HeaderLine = FluentColors.NeutralStroke1;
    public const uint HeaderText = FluentColors.NeutralForeground3;

    /// <summary>自動の段落番号。比べる文字と見分けられるように、薄くする。</summary>
    public const uint NumberText = FluentColors.NeutralForeground4;
    public const uint HiddenText = FluentColors.NeutralForeground4;

    /// <summary>反対側にしかない行と列の場所。</summary>
    public const uint Filler = FluentColors.NeutralBackground6;

    /// <summary>実物表示の、ページの縁。</summary>
    public const uint PageBorder = FluentColors.NeutralStroke1;

    public const uint Current = FluentColors.CompoundBrandStroke;

    /// <summary>選択範囲に重ねる色。</summary>
    public const uint Selection = 0x330F6CBD;

    public const uint BarTrack = FluentColors.NeutralBackground2;
    public const uint BarThumb = FluentColors.ScrollbarOverlay;

    /// <summary>差分の色。設定で変えられる。</summary>
    public static DifferenceColors Difference { get; set; } = DifferenceColors.From(DifferenceColors.Default);
}

/// <summary>差分を示す色。利用者が選んだ1色から、残りの色を作る。</summary>
/// <param name="Strong">違うセルと、スクロールバーの印。</param>
/// <param name="Pale">追加・削除された行と列。</param>
/// <param name="WeakMark">横スクロールバーの印のうち、表示中の行には差分がない列。</param>
/// <param name="MarkOutline">印の枠。</param>
public sealed record DifferenceColors(uint Strong, uint Pale, uint WeakMark, uint MarkOutline)
{
    public const uint Default = 0xFFFFD800;

    public static DifferenceColors From(uint color) =>
        new(color | 0xFF000000, Blend(color, 0xFFFFFF, 0.62), Blend(color, 0xFFFFFF, 0.55), Blend(color, 0x000000, 0.22));

    /// <summary>2つの色を混ぜる。割合が1に近いほど、2つ目の色に近づく。</summary>
    private static uint Blend(uint color, uint other, double ratio)
    {
        uint result = 0xFF;
        for (var shift = 16; shift >= 0; shift -= 8)
        {
            double a = (color >> shift) & 0xFF, b = (other >> shift) & 0xFF;
            result = (result << 8) | (uint)Math.Round(a + (b - a) * ratio);
        }

        return result;
    }

    /// <summary>「#FFD800」の形の色を読む。形が違えばfalse。</summary>
    public static bool TryParse(string? text, out uint color)
    {
        color = Default;
        var digits = text.AsSpan().Trim().TrimStart('#');
        if (digits.Length != 6 || !uint.TryParse(digits, System.Globalization.NumberStyles.HexNumber, null, out var value)) return false;
        color = 0xFF000000 | value;
        return true;
    }

    public static string Format(uint color) => $"#{color & 0xFFFFFF:X6}";
}
