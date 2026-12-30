using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using ExcelNumberFormat;
using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>セルの値を、Excelの表示形式に従った文字にする。画面に出すときに初めて使う。</summary>
public sealed partial class CellFormatter(Workbook workbook)
{
    private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");
    private static readonly ConcurrentDictionary<string, NumberFormat> Formats = new();

    public string Format(in Cell cell)
    {
        switch (cell.Kind)
        {
            case CellKind.Empty:
                return "";
            case CellKind.Boolean:
                return cell.Number != 0 ? "TRUE" : "FALSE";
            case CellKind.Text or CellKind.Error:
                return cell.Text;
        }

        var code = workbook.GetStyle(cell.Style).FormatCode;
        if (code.Length == 0) code = "General";
        var format = Formats.GetOrAdd(code, c => new NumberFormat(ToSupportedCode(c)));
        if (!format.IsValid) return cell.Number.ToString("G15", Japanese);

        var text = format.Format(cell.Number, Japanese, workbook.UsesDate1904).Trim();
        return code.Contains("gannen", StringComparison.OrdinalIgnoreCase) ? FirstEraYear().Replace(text, "元年") : text;
    }

    /// <summary>部品が対応していない日本語の書き方を、同じ意味の書き方に置き換える。</summary>
    private static string ToSupportedCode(string code)
    {
        // Windowsの設定に従う長い日付と時刻
        if (code.StartsWith("[$-F800]", StringComparison.OrdinalIgnoreCase)) return "yyyy\"年\"m\"月\"d\"日\"";
        if (code.StartsWith("[$-F400]", StringComparison.OrdinalIgnoreCase)) return "h:mm:ss";

        code = JapaneseLocale().Replace(code, "[$-411]");

        // 日本語版のExcelでは、地域の指定がなくても和暦になる
        if (!code.Contains("[$-", StringComparison.Ordinal) && Era().IsMatch(code)) code = "[$-411]" + code;

        // 曜日（aaaは「火」、aaaaは「火曜日」）。引用符や角かっこの中は変えない。
        return QuotedOrWeekday().Replace(code, m => m.Value[0] is 'a' or 'A' ? new string('d', Math.Min(m.Length, 4)) : m.Value);
    }

    [GeneratedRegex(@"\[\$-ja-JP[^\]]*\]", RegexOptions.IgnoreCase)]
    private static partial Regex JapaneseLocale();

    [GeneratedRegex("g{1,3}e{1,2}(?!n)", RegexOptions.IgnoreCase)]
    private static partial Regex Era();

    [GeneratedRegex("""
        "[^"]*"|\\.|\[[^\]]*\]|[aA]{3,}
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex QuotedOrWeekday();

    [GeneratedRegex("(?<=明治|大正|昭和|平成|令和)1年")]
    private static partial Regex FirstEraYear();
}
