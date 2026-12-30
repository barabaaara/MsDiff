namespace MsDiff.Core.Model;

/// <summary>文字の横位置。</summary>
public enum CellAlignment : byte
{
    /// <summary>指定なし。数値は右、文字列は左に寄せる。</summary>
    General,
    Left,
    Center,
    Right,
}

/// <summary>文字の縦位置。</summary>
public enum VerticalPosition : byte
{
    /// <summary>下。Excelで何も指定しないときの位置。</summary>
    Bottom,
    Top,
    Center,
}

/// <summary>文字の書式。</summary>
/// <param name="Size">大きさ（ポイント）。</param>
/// <param name="Color">色（0xAARRGGBB）。指定がなければ黒とする。</param>
public sealed record CellFont(string Name, double Size, uint Color, bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false)
{
    public const uint Black = 0xFF000000;

    public static CellFont Default { get; } = new("", 11, Black);
}

/// <summary>セルの一部だけに付いた、文字の書式。</summary>
/// <param name="Font">書式。セルの書式のままならnull。</param>
public readonly record struct TextRun(int Start, int Length, CellFont? Font);

/// <summary>セルの塗りつぶし。塗りつぶしがなければ、色は0。</summary>
/// <param name="Color">画面に出す色。網かけでは、2つの色を混ぜたもの。</param>
/// <param name="Pattern">網かけやグラデーションの名前。1色で塗るときはnull。</param>
public readonly record struct CellFill(uint Color, string? Pattern);

/// <summary>罫線の種類。同じ場所に2つの線があるときに優先されるものほど、後ろに並べる。</summary>
public enum LineStyle : byte
{
    None,
    Hair,
    Dotted,
    DashDotDot,
    DashDot,
    Dashed,
    Thin,
    MediumDashDotDot,
    SlantDashDot,
    MediumDashDot,
    MediumDashed,
    Medium,
    Thick,
    Double,
}

/// <summary>罫線1本。</summary>
public readonly record struct BorderLine(LineStyle Style, uint Color)
{
    /// <summary>隣り合うセルの両方に線があるときに、画面に出るほう。</summary>
    public static BorderLine Choose(BorderLine own, BorderLine other) => other.Style > own.Style ? other : own;
}

/// <summary>セルの罫線。</summary>
/// <param name="Falling">左上から右下への斜線。</param>
/// <param name="Rising">左下から右上への斜線。</param>
public sealed record CellBorders(BorderLine Left, BorderLine Top, BorderLine Right, BorderLine Bottom, BorderLine Falling, BorderLine Rising)
{
    public static CellBorders None { get; } = new(default, default, default, default, default, default);
}

/// <summary>セルの書式。</summary>
/// <param name="FormatCode">表示形式（<c>yyyy/m/d</c> など）。</param>
public sealed record CellStyle(string FormatCode, CellAlignment Alignment, bool WrapText)
{
    public static CellStyle Default { get; } = new("General", CellAlignment.General, false);

    // ここから下は、書式を比べるときだけ読む

    public CellFont Font { get; init; } = CellFont.Default;
    public CellFill Fill { get; init; }
    public CellBorders Borders { get; init; } = CellBorders.None;
    public VerticalPosition VerticalPosition { get; init; }

    /// <summary>字下げの深さ。</summary>
    public int Indent { get; init; }

    /// <summary>文字の角度。Excelの値のまま持つ（91から180は下向き、255は縦書き）。</summary>
    public int Rotation { get; init; }

    public bool ShrinkToFit { get; init; }

    /// <summary>値のないセルでも、塗りつぶしや罫線が見えるか。</summary>
    public bool IsVisibleWhenBlank => Fill.Color != 0 || Borders != CellBorders.None;
}
