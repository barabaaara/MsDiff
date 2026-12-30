namespace MsDiff.Core.Model;

/// <summary>シートの上の位置。セルと、その左上からの距離で表す。</summary>
/// <param name="X">セルの左端からの距離（96dpiのピクセル）。</param>
/// <param name="Y">セルの上端からの距離（96dpiのピクセル）。</param>
public readonly record struct SheetPoint(int Row, int Column, double X, double Y);

/// <summary>シートの上に置かれた、文字のある図形やテキストボックス。</summary>
/// <param name="Name">図形の名前（「テキスト ボックス 3」など）。</param>
/// <param name="Text">中の文字。段落の間は改行でつなぐ。</param>
public sealed record SheetShape(string Name, string Text, SheetPoint TopLeft, SheetPoint BottomRight)
{
    /// <summary>塗りつぶしがあり、下のセルが見えないか。</summary>
    public bool IsFilled { get; init; } = true;

    /// <summary>文字の大きさ（ポイント）。</summary>
    public double FontSize { get; init; } = 11;

    public CellAlignment Alignment { get; init; } = CellAlignment.Left;
    public VerticalPosition VerticalPosition { get; init; } = VerticalPosition.Top;
}
