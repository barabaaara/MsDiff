using System.Text;

namespace MsDiff.Core.Model;

/// <summary>
/// セルの数式。続いたセルに同じ数式を写した場合、ファイルには最初のセルの数式だけが書かれている。
/// 全部を文字に直すと時間とメモリがかかるので、元の数式と、そこからのずれで持つ。
/// </summary>
/// <param name="Source">元の数式（先頭の「=」は含まない）。</param>
/// <param name="RowShift">元の数式のセルから、何行下にあるか。</param>
/// <param name="IsArray">範囲全体で1つの、配列数式か。</param>
public readonly record struct CellFormula(int Column, string Source, int RowShift = 0, int ColumnShift = 0, bool IsArray = false) : IColumnItem
{
    /// <summary>Excelの数式バーに出るのと同じ文字。</summary>
    public string Text
    {
        get
        {
            var text = "=" + FormulaScanner.Shift(Source, RowShift, ColumnShift);
            return IsArray ? $"{{{text}}}" : text;
        }
    }
}

/// <summary>数式の中の、セルの番地。</summary>
/// <param name="Row">行（0から数える）。「A:C」のような列だけの指定では-1。</param>
/// <param name="Column">列（0から数える）。「1:3」のような行だけの指定では-1。</param>
/// <param name="IsRowFixed">行に「$」が付いているか。</param>
public readonly record struct CellReference(int Row, int Column, bool IsRowFixed, bool IsColumnFixed)
{
    /// <summary>数式を写したときと同じように、「$」のない行と列をずらす。</summary>
    public CellReference Shift(int rows, int columns) => this with
    {
        Row = Row < 0 || IsRowFixed ? Row : Row + rows,
        Column = Column < 0 || IsColumnFixed ? Column : Column + columns,
    };
}

/// <summary>数式を構成する部分の種類。</summary>
public enum FormulaPart
{
    /// <summary>関数名、演算子、文字列など。</summary>
    Other,

    /// <summary>「集計!」のようなシートの指定。</summary>
    Sheet,

    /// <summary>セルの番地。</summary>
    Reference,
}

/// <summary>数式を、セルの番地とそれ以外に分けながら、先頭から読む。</summary>
public ref struct FormulaScanner(ReadOnlySpan<char> formula)
{
    private const int MaxRows = 1_048_576;
    private const int MaxColumns = 16_384;

    private readonly ReadOnlySpan<char> _formula = formula;
    private int _position;
    private ReadOnlySpan<char> _nextSheet;

    public FormulaPart Part { get; private set; }

    /// <summary>今の部分の文字。</summary>
    public ReadOnlySpan<char> Text { get; private set; }

    /// <summary>番地。種類が番地のときだけ使う。</summary>
    public CellReference Reference { get; private set; }

    /// <summary>番地の前に付いているシートの名前。付いていなければ空。</summary>
    public ReadOnlySpan<char> Sheet { get; private set; }

    /// <summary>「A1:B5」のA1のような、範囲の始まりか。</summary>
    public readonly bool IsRangeStart => Next == ':';

    /// <summary>「A1:B5」のB5のような、範囲の終わりか。</summary>
    public bool IsRangeEnd { get; private set; }

    private readonly char Next => _position < _formula.Length ? _formula[_position] : '\0';

    /// <summary>次の部分に進む。終わりまで来たらfalse。</summary>
    public bool Read()
    {
        if (_position >= _formula.Length) return false;
        var start = _position;
        IsRangeEnd = start > 0 && _formula[start - 1] == ':';
        Part = FormulaPart.Other;
        switch (_formula[start])
        {
            case '"':
                SkipQuoted('"');
                break;
            case '\'':
                SkipQuoted('\'');
                if (Next == '!') EndSheet(_formula[(start + 1)..(_position - 1)]);
                break;
            case '[': // 表の列の指定か、別のファイルの番号
                SkipBrackets();
                SkipName();
                if (Next == '!') EndSheet(_formula[start.._position]);
                break;
            case '#': // #REF! などのエラー
                _position++;
                while (char.IsAsciiLetter(Next) || Next is '/' or '!' or '?' or '0') _position++;
                break;
            case var c when IsNameCharacter(c):
                SkipName();
                ReadName(_formula[start.._position]);
                break;
            default:
                _position++;
                break;
        }

        Text = _formula[start.._position];
        return true;
    }

    private void ReadName(ReadOnlySpan<char> name)
    {
        if (Next == '!') EndSheet(name);
        else if (Next != '(' && TryParse(name, allowsPartial: IsRangeEnd || IsRangeStart, out var reference))
        {
            Part = FormulaPart.Reference;
            Reference = reference;
            Sheet = _nextSheet;
            if (!IsRangeStart) _nextSheet = default; // 「集計!A1:B5」のシート名は、B5にもかかる
        }
    }

    private void EndSheet(ReadOnlySpan<char> name)
    {
        _position++;
        _nextSheet = name;
        Part = FormulaPart.Sheet;
        Sheet = name;
    }

    /// <summary>引用符で囲まれた部分を飛ばす。中の引用符は2つ重ねて書かれている。</summary>
    private void SkipQuoted(char quote)
    {
        for (_position++; _position < _formula.Length; _position++)
        {
            if (_formula[_position] != quote) continue;
            _position++;
            if (Next != quote) return;
        }
    }

    private void SkipBrackets()
    {
        var depth = 0;
        do
        {
            if (_formula[_position] == '[') depth++;
            else if (_formula[_position] == ']') depth--;
            _position++;
        }
        while (depth > 0 && _position < _formula.Length);
    }

    private void SkipName()
    {
        while (IsNameCharacter(Next)) _position++;
    }

    private static bool IsNameCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '$' or '_' or '.' or '\\' || c >= 0x80;

    /// <param name="allowsPartial">行だけ、列だけの指定も番地とみなすか。</param>
    private static bool TryParse(ReadOnlySpan<char> text, bool allowsPartial, out CellReference reference)
    {
        reference = default;
        var i = 0;
        var isColumnFixed = Skip(text, ref i, '$');
        int column = 0, letters = 0;
        for (; i < text.Length && letters < 4 && char.IsAsciiLetter(text[i]); i++, letters++) column = column * 26 + (char.ToUpperInvariant(text[i]) - 'A' + 1);
        var isRowFixed = letters == 0 ? isColumnFixed : Skip(text, ref i, '$');
        int row = 0, digits = 0;
        for (; i < text.Length && digits < 8 && char.IsAsciiDigit(text[i]); i++, digits++) row = row * 10 + (text[i] - '0');

        if (i < text.Length || column > MaxColumns || row > MaxRows || (digits > 0 && row == 0)) return false;
        if ((letters == 0 || digits == 0) && (!allowsPartial || (letters == 0 && digits == 0) || (digits == 0 && isRowFixed))) return false;
        reference = new CellReference(row - 1, column - 1, isRowFixed, letters > 0 && isColumnFixed);
        return true;

        static bool Skip(ReadOnlySpan<char> text, ref int i, char c)
        {
            if (i >= text.Length || text[i] != c) return false;
            i++;
            return true;
        }
    }

    /// <summary>数式を別のセルに写したときの文字を作る。</summary>
    public static string Shift(string formula, int rows, int columns)
    {
        if (rows == 0 && columns == 0) return formula;
        var result = new StringBuilder(formula.Length + 8);
        var scanner = new FormulaScanner(formula);
        while (scanner.Read())
        {
            if (scanner.Part == FormulaPart.Reference) Append(result, scanner.Reference, scanner.Reference.Shift(rows, columns));
            else result.Append(scanner.Text);
        }

        return result.ToString();
    }

    private static void Append(StringBuilder result, CellReference original, CellReference shifted)
    {
        if ((original.Row >= 0 && shifted.Row is < 0 or >= MaxRows) || (original.Column >= 0 && shifted.Column is < 0 or >= MaxColumns))
        {
            result.Append("#REF!");
            return;
        }

        if (shifted.Column >= 0) result.Append(shifted.IsColumnFixed ? "$" : "").Append(ColumnName.Get(shifted.Column));
        if (shifted.Row >= 0) result.Append(shifted.IsRowFixed ? "$" : "").Append(shifted.Row + 1);
    }
}

/// <summary>列記号（A、B、…、AA）。</summary>
public static class ColumnName
{
    public static string Get(int index) => index < 26 ? ((char)('A' + index)).ToString() : Get(index / 26 - 1) + (char)('A' + index % 26);
}
