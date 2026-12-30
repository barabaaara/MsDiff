using System.Globalization;
using System.Text;
using System.Xml;

namespace MsDiff.Core.Reading;

/// <summary>段落に付いている番号の指定。</summary>
/// <param name="List">番号の並びのID（<c>w:numId</c>）。0は「番号なし」を表す。</param>
/// <param name="Level">階層。0から始まる。</param>
internal readonly record struct NumberReference(int? List, int? Level);

/// <summary>
/// 自動の段落番号の付け方（<c>word/numbering.xml</c>）。
/// ファイルには番号の文字がないので、段落を順に数えて「1.2」などの文字を作る。
/// </summary>
internal sealed class Numbering
{
    public const int LevelCount = 9;

    /// <summary>番号の付け方のひな形。ひな形が同じ並びは、続きの番号になる。</summary>
    private readonly Dictionary<string, Definition> _definitions = [];
    private readonly Dictionary<int, NumberList> _lists = [];

    private sealed record Level(int Start, string Format, string? Custom, string Text, int? Restart, bool UsesDecimal, bool IsHidden);

    private sealed class Definition
    {
        public Level?[] Levels { get; } = new Level?[LevelCount];

        /// <summary>階層ごとの、結び付いている段落のスタイル。</summary>
        public string?[] Styles { get; } = new string?[LevelCount];

        /// <summary>番号のスタイルを定めているひな形なら、そのスタイル。</summary>
        public string? OwnStyle { get; set; }

        /// <summary>ほかのひな形の付け方を使うときの、番号のスタイル。</summary>
        public string? LinkedStyle { get; set; }
    }

    /// <param name="Starts">この並びだけの開始番号。指定のある階層を初めて使うときに、番号を付け直す。</param>
    private sealed record NumberList(string DefinitionId, Level?[] Levels, int?[] Starts);

    // ---- 読み込み ----

    /// <param name="reader">部品がないファイルではnull。</param>
    public static Numbering Read(XmlReader? reader)
    {
        var numbering = new Numbering();
        if (reader is null || reader.MoveToContent() != XmlNodeType.Element) return numbering;
        foreach (var name in reader.ReadElements())
        {
            if (name == "abstractNum") numbering.ReadDefinition(reader);
            else if (name == "num") numbering.ReadList(reader);
            else if (name == "numPicBullet") reader.SkipContent();
        }

        return numbering;
    }

    private void ReadDefinition(XmlReader reader)
    {
        var definition = _definitions[reader.GetLocalAttribute("abstractNumId") ?? ""] = new Definition();
        foreach (var name in reader.ReadElements())
        {
            switch (name)
            {
                case "lvl" when GetLevelIndex(reader) is { } index:
                    (definition.Levels[index], definition.Styles[index]) = ReadLevel(reader);
                    break;
                case "styleLink":
                    definition.OwnStyle = reader.GetLocalAttribute("val");
                    break;
                case "numStyleLink":
                    definition.LinkedStyle = reader.GetLocalAttribute("val");
                    break;
            }
        }
    }

    private void ReadList(XmlReader reader)
    {
        var id = GetNumber(reader, "numId");
        var definitionId = "";
        var levels = new Level?[LevelCount];
        var starts = new int?[LevelCount];
        int? index = null;
        foreach (var name in reader.ReadElements())
        {
            switch (name)
            {
                case "abstractNumId":
                    definitionId = reader.GetLocalAttribute("val") ?? "";
                    break;
                case "lvlOverride":
                    index = GetLevelIndex(reader);
                    break;
                case "startOverride" when index is { } i:
                    starts[i] = GetNumber(reader, "val");
                    break;
                case "lvl" when index is { } i:
                    levels[i] = ReadLevel(reader).Level with { Restart = null }; // Wordは、ここでの番号を付け直す指定を無視する
                    break;
            }
        }

        if (id is { } list) _lists[list] = new NumberList(definitionId, levels, starts);
    }

    private static (Level Level, string? Style) ReadLevel(XmlReader reader)
    {
        var level = new Level(0, "decimal", null, "", null, false, false);
        string? style = null;
        var usesSymbolFont = false;
        foreach (var name in reader.ReadElements())
        {
            switch (name)
            {
                case "start":
                    level = level with { Start = GetNumber(reader, "val") ?? 0 };
                    break;
                case "numFmt":
                    level = level with { Format = reader.GetLocalAttribute("val") ?? "decimal", Custom = reader.GetLocalAttribute("format") };
                    break;
                case "lvlText":
                    level = level with { Text = reader.GetLocalAttribute("val") ?? "" };
                    break;
                case "lvlRestart":
                    level = level with { Restart = GetNumber(reader, "val") };
                    break;
                case "isLgl":
                    level = level with { UsesDecimal = reader.IsOn() };
                    break;
                case "pStyle":
                    style = reader.GetLocalAttribute("val");
                    break;
                case "rFonts":
                    usesSymbolFont = SymbolLetters.IsSymbolFont(reader.GetLocalAttribute("ascii") ?? reader.GetLocalAttribute("hAnsi"));
                    break;
                case "vanish":
                    level = level with { IsHidden = reader.IsOn() };
                    break;
                case "Fallback": // 新しい種類の番号の、古いWord向けの書き方
                    reader.SkipContent();
                    break;
            }
        }

        if (level.Format == "bullet") level = level with { Text = SymbolLetters.Replace(level.Text, usesSymbolFont) };
        return (level, style);
    }

    private static int? GetLevelIndex(XmlReader reader) => GetNumber(reader, "ilvl") is >= 0 and < LevelCount and var index ? index : null;

    private static int? GetNumber(XmlReader reader, string attribute) =>
        int.TryParse(reader.GetLocalAttribute(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    // ---- 番号の計算 ----

    /// <summary>スタイルに結び付いている階層。なければnull。</summary>
    public int? FindLevel(int list, string style)
    {
        if (!_lists.TryGetValue(list, out var item) || GetDefinition(item) is not { } definition) return null;
        var index = Array.IndexOf(definition.Styles, style);
        return index < 0 ? null : index;
    }

    private Definition? GetDefinition(NumberList list)
    {
        var definition = _definitions.GetValueOrDefault(list.DefinitionId);
        return definition?.LinkedStyle is { } style ? _definitions.Values.FirstOrDefault(d => d.OwnStyle == style) ?? definition : definition;
    }

    /// <summary>ひと続きの文章（本文、ヘッダー、図形1つなど）の段落を、上から順に数える。</summary>
    public sealed class Counter(Numbering numbering)
    {
        /// <summary>ひな形ごとの、階層別の現在の番号。まだ使っていない階層はnull。</summary>
        private readonly Dictionary<Definition, int?[]> _numbers = [];
        private readonly HashSet<int> _restartedLists = [];

        /// <summary>次の段落の番号を返す。番号がなければ空の文字列。</summary>
        public string MoveNext(int list, int level)
        {
            if (level is < 0 or >= LevelCount || !numbering._lists.TryGetValue(list, out var item) || numbering.GetDefinition(item) is not { } definition) return "";
            if (!_numbers.TryGetValue(definition, out var numbers)) _numbers[definition] = numbers = new int?[LevelCount];
            if (item.Starts[level] is not null && _restartedLists.Add(list)) numbers[level] = null;

            Level? GetLevel(int index) => item.Levels[index] ?? definition.Levels[index];
            int GetStart(int index) => item.Starts[index] ?? GetLevel(index)?.Start ?? 1;

            if (GetLevel(level) is not { } current) return "";
            numbers[level] = numbers[level] + 1 ?? GetStart(level);
            for (var i = 0; i < level; i++) numbers[i] ??= GetLevel(i)?.Start ?? 1; // 飛ばした上の階層は、1つ目を使ったものとして数える
            for (var i = level + 1; i < LevelCount; i++)
            {
                // 上の階層の番号が進んだら、下の階層は最初から数え直す
                var restart = GetLevel(i)?.Restart is { } value && value <= i ? value : i;
                if (level < restart) numbers[i] = null;
            }

            if (current.IsHidden) return "";
            if (current.Format == "bullet") return current.Text;

            var text = new StringBuilder();
            for (var i = 0; i < current.Text.Length; i++)
            {
                // 「%1.%2」の「%1」は、1番目の階層の番号に置き換える
                if (current.Text[i] == '%' && i + 1 < current.Text.Length && current.Text[i + 1] is >= '1' and <= '9')
                {
                    var index = Math.Min(current.Text[++i] - '1', level);
                    if (GetLevel(index) is not { } part) continue;
                    var isDecimal = current.UsesDecimal && part.Format is not ("none" or "bullet" or "decimalZero");
                    text.Append(NumberFormats.Format(numbers[index]!.Value, isDecimal ? "decimal" : part.Format, part.Custom));
                }
                else
                {
                    text.Append(current.Text[i]);
                }
            }

            return text.ToString().Trim();
        }
    }
}
