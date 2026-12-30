using System.Text;
using ExcelDataReader;
using ExcelDataReader.Exceptions;
using MsDiff.Core.Model;
using CellStyle = MsDiff.Core.Model.CellStyle;

namespace MsDiff.Core.Reading;

/// <summary>旧形式（.xls）のファイルを読む。読めるのは値と表示形式、表の形だけで、数式、書式、図形は読めない。</summary>
public static class XlsReader
{
    /// <summary>標準フォントの数字1文字の幅。フォントの名前は読めないので、よく使われるＭＳ Ｐゴシックの11ポイントとみなす。</summary>
    private const int DigitWidth = 8;

    /// <summary>ExcelDataReaderが、幅の指定のない列で返す値。</summary>
    private const double UnspecifiedWidth = 8.43;

    public static Workbook Read(string path, CancellationToken cancel = default)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Excel 95までのファイルは、文字がシフトJISで書かれている
        try
        {
            using var stream = OfficePackage.OpenFile(path);
            using var reader = ExcelReaderFactory.CreateReader(stream, new ExcelReaderConfiguration { FallbackEncoding = Encoding.GetEncoding(932) });
            return ReadWorkbook(reader, cancel);
        }
        catch (InvalidPasswordException ex)
        {
            throw new CompareException(CompareError.Encrypted, path, ex);
        }
        catch (Exception ex) when (ex is not (CompareException or OperationCanceledException or OutOfMemoryException))
        {
            // 壊れたファイルでは、部品の中でさまざまな種類の例外が起きる
            throw new CompareException(ex is IOException and not EndOfStreamException ? CompareError.CannotOpen : CompareError.Corrupted, path, ex);
        }
    }

    private static Workbook ReadWorkbook(IExcelDataReader reader, CancellationToken cancel)
    {
        var styles = new Dictionary<CellStyle, int>();
        var sheets = new List<Sheet>();
        do sheets.Add(ReadSheet(reader, styles, cancel));
        while (reader.NextResult());

        return new Workbook(sheets, [.. styles.Keys], false, DigitWidth, [new ReadNote(NoteKind.LegacyFormat, "")]) { HasDetails = false };
    }

    private static Sheet ReadSheet(IExcelDataReader reader, Dictionary<CellStyle, int> styles, CancellationToken cancel)
    {
        var rows = new List<SheetRow?>();
        var cells = new List<Cell>();
        int rowCount = 0, columnCount = 0;
        for (var row = 0; reader.Read(); row++)
        {
            if ((row & 1023) == 0) cancel.ThrowIfCancellationRequested();
            cells.Clear();
            for (var column = 0; column < reader.FieldCount; column++)
            {
                if (ReadCell(reader, column, styles) is { IsEmpty: false } cell) cells.Add(cell);
            }

            var height = reader.RowHeight; // 非表示の行では0になる
            rows.Add(new SheetRow([.. cells], height > 0 ? height : null, height == 0));
            if (cells.Count == 0) continue;
            rowCount = row + 1;
            columnCount = Math.Max(columnCount, cells[^1].Column + 1);
        }

        var columns = new Dictionary<int, SheetColumn>();
        for (var column = 0; column < reader.FieldCount; column++)
        {
            if (reader.GetColumnWidth(column) is var width && width != UnspecifiedWidth) columns[column] = new SheetColumn(width, width == 0);
        }

        // 値のある範囲にかかる結合セルだけを残し、表の大きさに含める
        var merges = (reader.MergeCells ?? []).Where(m => m.FromRow < rowCount && m.FromColumn < columnCount)
            .Select(m => new MergeRange(m.FromRow, m.FromColumn, m.ToRow, m.ToColumn)).ToArray();
        foreach (var merge in merges)
        {
            rowCount = Math.Max(rowCount, merge.Bottom + 1);
            columnCount = Math.Max(columnCount, merge.Right + 1);
        }

        var result = new SheetRow?[rowCount];
        rows.CopyTo(0, result, 0, Math.Min(rows.Count, rowCount));
        return new Sheet(reader.Name ?? "", reader.VisibleState != "visible", result, columnCount, merges, columns, null, 13.5);
    }

    private static Cell ReadCell(IExcelDataReader reader, int column, Dictionary<CellStyle, int> styles)
    {
        if (reader.GetCellError(column) is { } error) return new Cell(column, CellKind.Error, 0, GetErrorText(error), GetStyle(false));
        switch (reader.GetValue(column))
        {
            case null or "":
                return default;
            case string text:
                text = text.Replace("\r\n", "\n").Replace('\r', '\n');
                return new Cell(column, CellKind.Text, 0, text, GetStyle(text.Contains('\n'))); // 折り返しの設定は読めないので、改行の有無で決める
            case bool value:
                return new Cell(column, CellKind.Boolean, value ? 1 : 0, null, GetStyle(false));
            case DateTime date:
                return new Cell(column, CellKind.Number, ToSerial(date), null, GetStyle(false));
            case TimeSpan time:
                return new Cell(column, CellKind.Number, time.TotalDays, null, GetStyle(false));
            case var number:
                return new Cell(column, CellKind.Number, XlsxReader.RoundToExcelPrecision(Convert.ToDouble(number)), null, GetStyle(false));
        }

        int GetStyle(bool wrapsText)
        {
            var index = reader.GetNumberFormatIndex(column);
            const int firstCustomFormat = 164;
            var code = index >= firstCustomFormat ? reader.GetNumberFormatString(column) ?? "General" : BuiltInFormats.Get(index);
            var alignment = reader.GetCellStyle(column).HorizontalAlignment switch
            {
                HorizontalAlignment.Left or HorizontalAlignment.Filled or HorizontalAlignment.Justified or HorizontalAlignment.Distributed => CellAlignment.Left,
                HorizontalAlignment.Center or HorizontalAlignment.CenteredAcrossSelection => CellAlignment.Center,
                HorizontalAlignment.Right => CellAlignment.Right,
                _ => CellAlignment.General,
            };
            var style = new CellStyle(code, alignment, wrapsText);
            if (styles.TryGetValue(style, out var number)) return number;
            return styles[style] = styles.Count;
        }
    }

    /// <summary>日付を、Excelの中で使われている数値に戻す。部品は、1900年の最初の2か月を1日進めて返す（Excelの暦の誤りを直すため）。</summary>
    private static double ToSerial(DateTime date)
    {
        const double firstShifted = 61;
        var serial = date.ToOADate();
        return XlsxReader.RoundToExcelPrecision(serial < firstShifted ? serial - 1 : serial);
    }

    private static string GetErrorText(CellError error) => error switch
    {
        CellError.NULL => "#NULL!",
        CellError.DIV0 => "#DIV/0!",
        CellError.VALUE => "#VALUE!",
        CellError.REF => "#REF!",
        CellError.NAME => "#NAME?",
        CellError.NUM => "#NUM!",
        CellError.NA => "#N/A",
        _ => "#GETTING_DATA",
    };
}
