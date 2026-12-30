using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>Excelのファイルから、値と数式のほかに読む内容。</summary>
[Flags]
public enum WorkbookContents
{
    ValuesOnly = 0,

    /// <summary>文字、塗りつぶし、罫線などの書式。値のないセルの書式も読む。</summary>
    Formats = 1,

    /// <summary>図形の中の文字。</summary>
    Shapes = 2,
}

/// <summary>.xlsx / .xlsm を読む。要素は名前空間ではなく名前だけで見分けるので、厳密な形式で保存されたファイルも読める。</summary>
public sealed partial class XlsxReader
{
    /// <summary>行と列の上限（Excelの仕様）。これを超える番号は壊れているとみなす。</summary>
    private const int MaxRows = 1_048_576;
    private const int MaxColumns = 16_384;

    /// <summary>値のある範囲から、これより離れた行と列にある、書式だけのセルは読まない。</summary>
    private const int MaxBlankRows = 2_000;
    private const int MaxBlankColumns = 200;

    private readonly string _path;
    private readonly OfficePackage _package;
    private readonly WorkbookContents _contents;
    private readonly CancellationToken _cancel;
    private readonly List<ReadNote> _notes = [];
    private readonly Dictionary<string, TextRun[]> _textRuns = new(ReferenceEqualityComparer.Instance);
    private string[] _sharedStrings = [];
    private CellStyle[] _styles = [];

    /// <summary>色を読む部品。書式を読まないときはnull。</summary>
    private ColorReader? _colors;

    private XlsxReader(string path, OfficePackage package, WorkbookContents contents, CancellationToken cancel)
    {
        _path = path;
        _package = package;
        _contents = contents;
        _cancel = cancel;
    }

    public static Workbook Read(string path, WorkbookContents contents = WorkbookContents.Shapes, CancellationToken cancel = default) =>
        OfficePackage.Read(path, package => new XlsxReader(path, package, contents, cancel).ReadWorkbook());

    private Workbook ReadWorkbook()
    {
        var bookPart = _package.GetMainPart("xl/workbook.xml");
        var links = _package.ReadRelationships(bookPart);

        var entries = new List<(string Name, bool Hidden, string Part)>();
        var usesDate1904 = false;
        using (var reader = _package.OpenRequiredPart(bookPart))
        {
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.LocalName == "workbookPr") usesDate1904 = IsTrue(reader.GetAttribute("date1904"));
                if (reader.LocalName != "sheet") continue;

                var name = reader.GetAttribute("name") ?? "";
                if (reader.GetRelationshipId() is not { } id || !links.TryGetValue(id, out var link)) continue;
                if (link.Type == "worksheet") entries.Add((name, reader.GetAttribute("state") is "hidden" or "veryHidden", link.Target));
                else _notes.Add(new ReadNote(NoteKind.UnsupportedSheet, name)); // グラフだけのシートなど
            }
        }

        string? Find(string type) => links.Values.FirstOrDefault(l => l.Type == type).Target;
        if (_contents.HasFlag(WorkbookContents.Formats)) _colors = ColorReader.Create(_package, Find("theme"), Find("styles"));
        (_styles, var digitWidth) = StylesReader.Read(_package, Find("styles"), _colors);
        _sharedStrings = ReadSharedStrings(Find("sharedStrings"));

        var sheets = new List<Sheet>();
        foreach (var (name, hidden, part) in entries)
        {
            try
            {
                sheets.Add(ReadAttachments(ReadSheet(name, hidden, part), part, digitWidth));
            }
            catch (Exception ex) when (entries.Count > 1 && (OfficePackage.IsBroken(ex) || ex is CompareException { Error: CompareError.Corrupted }))
            {
                _notes.Add(new ReadNote(NoteKind.UnreadableSheet, name)); // ほかのシートは比べられるので続ける
            }
        }

        if (sheets.Count == 0 && _notes.Any(n => n.Kind == NoteKind.UnreadableSheet)) throw new CompareException(CompareError.Corrupted, _path);
        return new Workbook(sheets, _styles, usesDate1904, digitWidth, _notes) { TextRuns = _textRuns };
    }

    /// <summary>シートに付いている図形を読み、比べない内容（画像、コメントなど）があれば注意書きに加える。</summary>
    private Sheet ReadAttachments(Sheet sheet, string part, int digitWidth)
    {
        var links = _package.ReadRelationships(part).Values;
        if (links.Any(r => r.Type is "comments" or "threadedComment")) _notes.Add(new ReadNote(NoteKind.Comment, sheet.Name));
        if (links.FirstOrDefault(r => r.Type == "drawing").Target is not { } drawing) return sheet;
        try
        {
            var (shapes, hasPictures) = DrawingReader.Read(_package, drawing, sheet, digitWidth);
            if (hasPictures) _notes.Add(new ReadNote(NoteKind.Drawing, sheet.Name));
            return _contents.HasFlag(WorkbookContents.Shapes) ? sheet.WithShapes(shapes) : sheet;
        }
        catch (Exception ex) when (OfficePackage.IsBroken(ex)) // 図形が読めなくても、セルは比べられる
        {
            _notes.Add(new ReadNote(NoteKind.Drawing, sheet.Name));
            return sheet;
        }
    }

    private static bool IsTrue(string? value) => value is "1" or "true";

    private static int ParseInt(string? value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : fallback;

    private static double? ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : null;

    // ---- 共有文字列 ----

    private string[] ReadSharedStrings(string? part)
    {
        using var reader = part is null ? null : _package.OpenPart(part);
        if (reader is null) return [];

        var strings = new List<string>();
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "si") continue;
            if ((strings.Count & 4095) == 0) _cancel.ThrowIfCancellationRequested();
            strings.Add(ReadRichText(reader));
        }

        return [.. strings];
    }

    /// <summary>文字列の要素を読む。書式ごとに分かれた文字をつなぎ、ふりがな（rPh）は除く。</summary>
    private string ReadRichText(XmlReader reader)
    {
        if (reader.IsEmptyElement) return "";

        var depth = reader.Depth;
        string? first = null;
        StringBuilder? builder = null;
        var isText = false;
        List<(int Start, CellFont Font)>? fonts = null; // 書式を読むときだけ使う
        while (reader.Read() && reader.Depth > depth)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element when reader.LocalName == "rPh":
                    reader.SkipContent();
                    break;
                case XmlNodeType.Element when reader.LocalName == "rPr" && _colors is not null:
                    (fonts ??= []).Add((builder?.Length ?? first?.Length ?? 0, StylesReader.ReadFont(reader, _colors)));
                    break;
                case XmlNodeType.Element:
                    isText = reader.LocalName == "t" && !reader.IsEmptyElement;
                    break;
                case XmlNodeType.EndElement:
                    isText = false;
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace when isText:
                    if (first is null) first = reader.Value;
                    else (builder ??= new StringBuilder(first)).Append(reader.Value);
                    break;
            }
        }

        var raw = builder?.ToString() ?? first ?? "";
        var text = Unescape(raw);
        if (fonts is not null && text.Length > 0 && text.Length == raw.Length) // 文字の置き換えで位置がずれたものは、書式の区切りが分からない
        {
            var runs = fonts.Select((f, i) => new TextRun(f.Start, (i + 1 < fonts.Count ? fonts[i + 1].Start : text.Length) - f.Start, f.Font)).ToList();
            if (runs[0].Start > 0) runs.Insert(0, new TextRun(0, runs[0].Start, null)); // 先頭の書式のない部分は、セルの書式になる
            _textRuns[text] = [.. runs.Where(r => r.Length > 0)];
        }

        return text;
    }

    /// <summary>XMLに書けない文字の置き換え（_x000D_ など）を元に戻し、改行をLFにそろえる。</summary>
    private static string Unescape(string text)
    {
        if (text.Contains("_x", StringComparison.Ordinal))
            text = EscapedCharacter().Replace(text, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        return text.Contains('\r') ? text.Replace("\r\n", "\n").Replace('\r', '\n') : text;
    }

    [GeneratedRegex("_x([0-9A-Fa-f]{4})_")]
    private static partial Regex EscapedCharacter();

    [GeneratedRegex(@"_xl(?:fn|ws|pm|udf)\.")]
    private static partial Regex InternalPrefix();

    // ---- シート ----

    private Sheet ReadSheet(string name, bool hidden, string part)
    {
        var rows = new List<SheetRow?>();
        var columns = new Dictionary<int, SheetColumn>();
        var merges = new List<MergeRange>();
        double? defaultWidth = null;
        double defaultHeight = 15;
        int rowCount = 0, columnCount = 0, formulaCount = 0;
        int blankRowCount = 0, blankColumnCount = 0; // 見える書式だけがあるセルの範囲

        using (var reader = _package.OpenRequiredPart(part))
        {
            var cells = new CellListReader(this, reader, columns);
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                switch (reader.LocalName)
                {
                    case "sheetFormatPr":
                        defaultHeight = ParseDouble(reader.GetAttribute("defaultRowHeight")) ?? defaultHeight;
                        defaultWidth = ParseDouble(reader.GetAttribute("defaultColWidth"));
                        break;
                    case "col":
                        ReadColumn(reader, columns);
                        break;
                    case "row":
                        var index = ParseInt(reader.GetAttribute("r"), rows.Count + 1) - 1;
                        if (index is < 0 or >= MaxRows) throw new InvalidDataException("行番号が正しくない");
                        if ((index & 1023) == 0) _cancel.ThrowIfCancellationRequested();
                        var row = cells.ReadRow(index);
                        while (rows.Count <= index) rows.Add(null);
                        rows[index] = row;
                        if (row.Cells.Length > 0)
                        {
                            rowCount = Math.Max(rowCount, index + 1);
                            columnCount = Math.Max(columnCount, row.Cells[^1].Column + 1);
                        }

                        if (cells.LastVisibleBlank >= 0)
                        {
                            blankRowCount = index + 1;
                            blankColumnCount = Math.Max(blankColumnCount, cells.LastVisibleBlank + 1);
                        }

                        break;
                    case "mergeCell":
                        if (ParseRange(reader.GetAttribute("ref")) is { } range) merges.Add(range);
                        break;
                }
            }

            formulaCount = cells.FormulaWithoutValueCount;
        }

        if (formulaCount > 0) _notes.Add(new ReadNote(NoteKind.FormulaWithoutValue, name, formulaCount));

        // 値のある範囲にかかる結合セルだけを残し、表の大きさに含める
        var used = merges.Where(m => m.Top < rowCount && m.Left < columnCount).ToArray();
        foreach (var merge in used)
        {
            rowCount = Math.Max(rowCount, merge.Bottom + 1);
            columnCount = Math.Max(columnCount, merge.Right + 1);
        }

        // 書式だけのセルは、値から離れすぎていなければ表に含める
        if (blankRowCount > rowCount + MaxBlankRows || blankColumnCount > columnCount + MaxBlankColumns) _notes.Add(new ReadNote(NoteKind.FarFormat, name));
        rowCount = Math.Max(rowCount, Math.Min(blankRowCount, rowCount + MaxBlankRows));
        columnCount = Math.Max(columnCount, Math.Min(blankColumnCount, columnCount + MaxBlankColumns));

        var result = new SheetRow?[rowCount];
        rows.CopyTo(0, result, 0, Math.Min(rows.Count, rowCount));
        return new Sheet(name, hidden, result, columnCount, used, columns, defaultWidth, defaultHeight);
    }

    private static void ReadColumn(XmlReader reader, Dictionary<int, SheetColumn> columns)
    {
        var first = ParseInt(reader.GetAttribute("min"), 0) - 1;
        var last = Math.Min(ParseInt(reader.GetAttribute("max"), 0), MaxColumns) - 1;
        var column = new SheetColumn(ParseDouble(reader.GetAttribute("width")) ?? 0, IsTrue(reader.GetAttribute("hidden")), ParseInt(reader.GetAttribute("style"), 0));
        for (var i = Math.Max(first, 0); i <= last; i++) columns[i] = column;
    }

    /// <summary>
    /// 有効数字15桁に丸める。Excelが扱うのは15桁までなので、それより細かい違いは捨てる。
    /// 保存したソフトの違いだけで、見た目が同じ値が差分になるのを防ぐ。
    /// </summary>
    internal static double RoundToExcelPrecision(double value) =>
        double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>「B2:D5」のような範囲を読む。</summary>
    private static MergeRange? ParseRange(string? text)
    {
        var parts = text?.Split(':');
        if (parts?.Length != 2) return null;
        var (left, top) = ParseReference(parts[0]);
        var (right, bottom) = ParseReference(parts[1]);
        return left < 0 || top < 0 || right < left || bottom < top ? null : new MergeRange(top, left, bottom, right);
    }

    private static (int Column, int Row) ParseReference(string text)
    {
        var column = ParseColumn(text, out var length);
        return (column, ParseInt(text[length..], 0) - 1);
    }

    /// <summary>「AB12」の列の部分を、0から始まる番号にする。</summary>
    private static int ParseColumn(ReadOnlySpan<char> text, out int length)
    {
        var column = 0;
        length = 0;
        while (length < text.Length && length < 4 && char.ToUpperInvariant(text[length]) is >= 'A' and <= 'Z' and var c)
        {
            column = column * 26 + (c - 'A' + 1);
            length++;
        }

        return column > MaxColumns ? -1 : column - 1;
    }

    /// <summary>1行分のセルを読む。何万行も続けて使うので、作業用の領域を使い回す。</summary>
    private sealed class CellListReader(XlsxReader owner, XmlReader reader, Dictionary<int, SheetColumn> columns)
    {
        private readonly string[] _sharedStrings = owner._sharedStrings;
        private readonly List<Cell> _cells = [];
        private readonly List<CellFormula> _formulas = [];
        private readonly List<BlankCell> _blanks = [];

        /// <summary>いくつかのセルで共有している数式。最初のセルに書かれている。</summary>
        private readonly Dictionary<int, (string Source, int Row, int Column)> _sharedFormulas = [];

        /// <summary>書式ごとに、値のないセルでも見えるか。書式を読まないときは空。</summary>
        private readonly bool[] _isVisible = owner._colors is null ? [] : [.. owner._styles.Select(s => s.IsVisibleWhenBlank)];

        private char[] _buffer = new char[64];
        private int _row;
        private int _rowStyle;

        /// <summary>計算結果が保存されていない数式の数。</summary>
        public int FormulaWithoutValueCount { get; private set; }

        /// <summary>最後に読んだ行の、見える書式だけがある最後の列。なければ-1。</summary>
        public int LastVisibleBlank { get; private set; }

        public SheetRow ReadRow(int row)
        {
            var height = IsTrue(reader.GetAttribute("customHeight")) || reader.GetAttribute("ht") is not null ? ParseDouble(reader.GetAttribute("ht")) : null;
            var hidden = IsTrue(reader.GetAttribute("hidden"));
            (_row, _rowStyle, LastVisibleBlank) = (row, _isVisible.Length > 0 && IsTrue(reader.GetAttribute("customFormat")) ? ParseInt(reader.GetAttribute("s"), -1) : -1, -1);
            _cells.Clear();
            _formulas.Clear();
            _blanks.Clear();
            if (!reader.IsEmptyElement)
            {
                var depth = reader.Depth;
                var next = 0;
                var sorted = true;
                while (reader.Read() && reader.Depth > depth)
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "c") continue;
                    var reference = reader.GetAttribute("r");
                    var column = reference is null ? next : ParseColumn(reference, out _);
                    if (column is < 0 or >= MaxColumns) throw new InvalidDataException("列番号が正しくない");
                    sorted &= column >= next;
                    next = column + 1;
                    var cell = ReadCell(column);
                    if (!cell.IsEmpty) _cells.Add(cell);
                }

                if (!sorted)
                {
                    _cells.Sort((a, b) => a.Column.CompareTo(b.Column));
                    _formulas.Sort((a, b) => a.Column.CompareTo(b.Column));
                    _blanks.Sort((a, b) => a.Column.CompareTo(b.Column));
                }
            }

            if (_cells.Count == 0 && _formulas.Count == 0 && _blanks.Count == 0 && _rowStyle < 0 && height is null && !hidden) return SheetRow.Empty;
            return new SheetRow([.. _cells], height, hidden) { Formulas = [.. _formulas], Blanks = [.. _blanks], Style = _rowStyle };
        }

        /// <summary>値のないセルの書式を残す。見えない書式でも、行や列の書式を打ち消しているときは残す。</summary>
        private void AddBlank(int column, int style)
        {
            var inherited = _rowStyle >= 0 ? _rowStyle : columns.TryGetValue(column, out var c) ? c.Style : 0;
            if (IsVisible(style)) LastVisibleBlank = Math.Max(LastVisibleBlank, column);
            else if (!IsVisible(inherited)) return;
            _blanks.Add(new BlankCell(column, style));

            bool IsVisible(int s) => (uint)s < (uint)_isVisible.Length && _isVisible[s];
        }

        private Cell ReadCell(int column)
        {
            var type = reader.GetAttribute("t");
            var style = ParseInt(reader.GetAttribute("s"), 0);
            Cell value = default;
            var hasFormula = false;
            if (!reader.IsEmptyElement)
            {
                var depth = reader.Depth;
                while (reader.Read() && reader.Depth > depth)
                {
                    if (reader.NodeType != XmlNodeType.Element) continue;
                    switch (reader.LocalName)
                    {
                        case "v":
                            value = ReadValue(column, type, style);
                            break;
                        case "f":
                            hasFormula = ReadFormula(column);
                            break;
                        case "is":
                            var text = owner.ReadRichText(reader);
                            if (text.Length > 0) value = new Cell(column, CellKind.Text, 0, text, style);
                            break;
                    }
                }
            }

            // 計算結果が保存されていない数式は、数式そのものを文字列として扱う
            if (hasFormula && value.IsEmpty && type is not "str")
            {
                FormulaWithoutValueCount++;
                return new Cell(column, CellKind.Text, 0, _formulas[^1].Text, style);
            }

            if (value.IsEmpty && _isVisible.Length > 0) AddBlank(column, style);
            return value;
        }

        /// <summary>数式を読んで覚える。数式の文字がなければfalseを返す。</summary>
        private bool ReadFormula(int column)
        {
            var type = reader.GetAttribute("t");
            var index = type == "shared" ? ParseInt(reader.GetAttribute("si"), -1) : -1;
            var source = ReadString();
            if (source.Contains("_xl", StringComparison.Ordinal)) source = InternalPrefix().Replace(source, ""); // 新しい関数に付く、画面には出ない目印
            CellFormula formula;
            if (source.Length > 0)
            {
                formula = new CellFormula(column, source, IsArray: type == "array");
                if (index >= 0) _sharedFormulas[index] = (source, _row, column);
            }
            else if (_sharedFormulas.TryGetValue(index, out var shared)) formula = new CellFormula(column, shared.Source, _row - shared.Row, column - shared.Column);
            else return false; // データテーブルなど、数式の文字がないもの

            _formulas.Add(formula);
            return true;
        }

        private Cell ReadValue(int column, string? type, int style)
        {
            switch (type)
            {
                case "s":
                    var index = ParseIndex(ReadChars());
                    if ((uint)index >= (uint)_sharedStrings.Length) throw new InvalidDataException("共有文字列の番号が正しくない");
                    return _sharedStrings[index].Length == 0 ? default : new Cell(column, CellKind.Text, 0, _sharedStrings[index], style);
                case "str" or "inlineStr":
                    var text = Unescape(ReadString());
                    return text.Length == 0 ? default : new Cell(column, CellKind.Text, 0, text, style);
                case "b":
                    return new Cell(column, CellKind.Boolean, ReadChars() is "1" or "true" ? 1 : 0, null, style);
                case "e":
                    return new Cell(column, CellKind.Error, 0, ReadString(), style);
                case "d":
                    var date = ReadString();
                    return DateTime.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                        ? new Cell(column, CellKind.Number, parsed.ToOADate(), null, style)
                        : new Cell(column, CellKind.Text, 0, date, style);
                default:
                    var chars = ReadChars();
                    return chars.IsEmpty ? default : new Cell(column, CellKind.Number, ParseNumber(chars), null, style);
            }
        }

        private static double ParseNumber(ReadOnlySpan<char> text)
        {
            var value = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            return text.Length <= 15 ? value : RoundToExcelPrecision(value);
        }

        private static int ParseIndex(ReadOnlySpan<char> text) => int.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

        private string ReadString() => ReadChars(trim: false).ToString();

        /// <summary>要素の中の文字を、文字列を作らずに読む。</summary>
        private ReadOnlySpan<char> ReadChars(bool trim = true)
        {
            var length = 0;
            if (!reader.IsEmptyElement)
            {
                var depth = reader.Depth;
                while (reader.Read() && reader.Depth > depth)
                {
                    if (reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)) continue;
                    int count;
                    while ((count = reader.ReadValueChunk(_buffer, length, _buffer.Length - length)) > 0)
                    {
                        length += count;
                        if (length == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
                    }
                }
            }

            var result = _buffer.AsSpan(0, length);
            return trim ? result.Trim() : result;
        }
    }
}
