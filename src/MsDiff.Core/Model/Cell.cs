namespace MsDiff.Core.Model;

/// <summary>セルの値の種類。</summary>
public enum CellKind : byte
{
    Empty,
    Number,
    Text,
    Boolean,
    Error,
}

/// <summary>
/// 1つのセル。50,000行の表では100万個になるため、構造体にしてメモリを節約する。
/// </summary>
public readonly struct Cell(int column, CellKind kind, double number, string? text, int style) : IColumnItem
{
    private readonly string? _text = text;

    /// <summary>列番号（A列が0）。</summary>
    public int Column { get; } = column;

    /// <summary>書式の番号。<see cref="Workbook.Styles"/> の位置を示す。</summary>
    public int Style { get; } = style;

    public CellKind Kind { get; } = kind;

    /// <summary>数値と日付の値。真偽値では1か0。</summary>
    public double Number { get; } = number;

    /// <summary>文字列とエラーの値。それ以外は空文字。</summary>
    public string Text => _text ?? "";

    public bool IsEmpty => Kind == CellKind.Empty;
}
