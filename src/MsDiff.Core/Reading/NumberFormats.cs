using System.Globalization;

namespace MsDiff.Core.Reading;

/// <summary>Wordの段落番号の、番号の種類（<c>w:numFmt</c>）ごとの書き方。</summary>
internal static class NumberFormats
{
    private const string Aiueo = "アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワヲン";
    private const string AiueoHalf = "ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜｦﾝ";
    private const string Iroha = "イロハニホヘトチリヌルヲワカヨタレソツネナラムウヰノオクヤマケフコエテアサキユメミシヱヒモセスン";
    private const string IrohaHalf = "ｲﾛﾊﾆﾎﾍﾄﾁﾘﾇﾙｦﾜｶﾖﾀﾚｿﾂﾈﾅﾗﾑｳヰﾉｵｸﾔﾏｹﾌｺｴﾃｱｻｷﾕﾒﾐｼヱﾋﾓｾｽﾝ";

    /// <param name="format">番号の種類。知らない種類は、普通の数字にする。</param>
    /// <param name="custom">種類が <c>custom</c> のときの見本（<c>001, 002, 003, ...</c> など）。</param>
    public static string Format(int value, string format, string? custom = null) => format switch
    {
        "none" or "bullet" => "",
        "decimalZero" => value.ToString("00", CultureInfo.InvariantCulture),
        "custom" => value.ToString(new string('0', CountDigits(custom)), CultureInfo.InvariantCulture),
        "upperRoman" => ToRoman(value),
        "lowerRoman" => ToRoman(value).ToLowerInvariant(),
        "upperLetter" => Repeat("ABCDEFGHIJKLMNOPQRSTUVWXYZ", value),
        "lowerLetter" => Repeat("abcdefghijklmnopqrstuvwxyz", value),
        "ordinal" => ToOrdinal(value),
        "numberInDash" => $"- {value} -",
        "decimalFullWidth" or "decimalFullWidth2" => string.Concat(ToDecimal(value).Select(c => c == '-' ? '－' : (char)(c - '0' + '０'))),
        "decimalEnclosedCircle" or "decimalEnclosedCircleChinese" => Pick('①', 20, value),
        "decimalEnclosedParen" => Pick('⑴', 20, value),
        "decimalEnclosedFullstop" => Pick('⒈', 20, value),
        "ideographEnclosedCircle" => Pick('㊀', 10, value),
        "ideographTraditional" => Pick("甲乙丙丁戊己庚辛壬癸", value),
        "ideographZodiac" => Pick("子丑寅卯辰巳午未申酉戌亥", value),
        "aiueoFullWidth" => Repeat(Aiueo, value),
        "aiueo" => Repeat(AiueoHalf, value),
        "irohaFullWidth" => Repeat(Iroha, value),
        "iroha" => Repeat(IrohaHalf, value),
        "japaneseCounting" or "chineseCounting" or "chineseCountingThousand" or "taiwaneseCounting" or "taiwaneseCountingThousand" =>
            ToKanji(value, "一二三四五六七八九", "十百千万", showsOne: false),
        "japaneseLegal" => ToKanji(value, "壱弐参四伍六七八九", "拾百阡萬", showsOne: true),
        "japaneseDigitalTenThousand" or "ideographDigital" or "taiwaneseDigital" => string.Concat(ToDecimal(value).Select(c => c == '-' ? '-' : "〇一二三四五六七八九"[c - '0'])),
        _ => ToDecimal(value),
    };

    private static string ToDecimal(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>見本の最初の番号の桁数。</summary>
    private static int CountDigits(string? custom) => Math.Clamp(custom?.TakeWhile(char.IsAsciiDigit).Count() ?? 1, 1, 9);

    /// <summary>決まった数しかない文字から選ぶ。足りなくなったら、普通の数字にする。</summary>
    private static string Pick(string letters, int value) => value >= 1 && value <= letters.Length ? letters[value - 1].ToString() : ToDecimal(value);

    private static string Pick(char first, int count, int value) => value >= 1 && value <= count ? ((char)(first + value - 1)).ToString() : ToDecimal(value);

    /// <summary>文字を順に使い、最後まで来たら、2つずつ重ねて最初に戻る（z の次は aa）。</summary>
    private static string Repeat(string letters, int value)
    {
        const int maxRepeat = 20; // 壊れたファイルの大きな番号で、長くなりすぎるのを防ぐ
        var count = (value - 1) / letters.Length + 1;
        return value < 1 || count > maxRepeat ? ToDecimal(value) : new string(letters[(value - 1) % letters.Length], count);
    }

    private static string ToRoman(int value)
    {
        if (value is < 1 or > 9999) return ToDecimal(value);
        (int Value, string Text)[] parts =
            [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
        var result = "";
        foreach (var part in parts)
        {
            for (; value >= part.Value; value -= part.Value) result += part.Text;
        }

        return result;
    }

    private static string ToOrdinal(int value) => ToDecimal(value) + (value % 100 is >= 11 and <= 13 ? "th" : (value % 10) switch
    {
        1 => "st",
        2 => "nd",
        3 => "rd",
        _ => "th",
    });

    /// <summary>漢数字にする。</summary>
    /// <param name="units">十、百、千、万にあたる文字。</param>
    /// <param name="showsOne">「一十」のように、位の前の1を省かずに書くか。</param>
    private static string ToKanji(int value, string digits, string units, bool showsOne)
    {
        if (value is < 1 or > 99_999_999) return ToDecimal(value);
        return value >= 10_000 ? ToGroup(value / 10_000, isUpper: true) + units[3] + ToGroup(value % 10_000, isUpper: false) : ToGroup(value, isUpper: false);

        string ToGroup(int number, bool isUpper)
        {
            var result = "";
            for (var (place, power) = (3, 1000); place >= 0; place--, power /= 10)
            {
                var digit = number / power % 10;
                if (digit == 0) continue;
                if (digit > 1 || place == 0 || showsOne || (isUpper && place == 3)) result += digits[digit - 1];
                if (place > 0) result += units[place - 1];
            }

            return result;
        }
    }
}
