using System.Globalization;
using System.Text;
using System.Xml;
using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>
/// .docx / .docm を読み、段落と表の行を上から順に並べる。
/// 変更履歴は、すべて承諾した状態として読む（追加された文字は含め、削除された文字は除く）。
/// </summary>
public sealed class DocxReader
{
    private readonly OfficePackage _package;
    private readonly CancellationToken _cancel;
    private readonly List<ReadNote> _notes = [];

    /// <summary>ヘッダーとフッターの参照。セクションの順に並ぶ。</summary>
    private readonly List<(int Section, string Kind, string Type, string Id)> _headers = [];
    private Dictionary<string, ParagraphStyle> _styles = [];
    private Numbering _numbering = Numbering.Read(null);
    private int _sectionCount;
    private int _pictureCount;

    /// <summary>段落のスタイルのうち、比較の画面で使うもの。</summary>
    private readonly record struct ParagraphStyle(int HeadingLevel, NumberReference Number);

    private DocxReader(OfficePackage package, CancellationToken cancel)
    {
        _package = package;
        _cancel = cancel;
    }

    public static Document Read(string path, CancellationToken cancel = default) =>
        OfficePackage.Read(path, package => new DocxReader(package, cancel).ReadDocument());

    private Document ReadDocument()
    {
        var mainPart = _package.GetMainPart("word/document.xml");
        var links = _package.ReadRelationships(mainPart);
        string? Find(string type) => links.Values.FirstOrDefault(l => l.Type == type).Target;

        _numbering = ReadNumbering(Find("numbering"));
        _styles = ReadStyles(Find("styles"));
        List<DocItem> items = [];
        using (var reader = _package.OpenRequiredPart(mainPart)) new PartReader(this, reader, mainPart).ReadAll(items);

        AddHeaders(items, links, UsesEvenHeaders(Find("settings")));
        AddNotes(items, Find("footnotes"), "脚注");
        AddNotes(items, Find("endnotes"), "文末脚注");
        if (_pictureCount > 0) _notes.Add(new ReadNote(NoteKind.Picture, "", _pictureCount));
        return new Document(items, _notes);
    }

    // ---- 本文以外の部分 ----

    private void AddHeaders(List<DocItem> items, Dictionary<string, Relationship> links, bool usesEvenHeaders)
    {
        var showsSection = _headers.Select(h => h.Section).Distinct().Count() > 1;
        foreach (var (section, kind, type, id) in _headers)
        {
            if (!links.TryGetValue(id, out var link) || (type == "even" && !usesEvenHeaders)) continue;
            var details = new List<string>();
            if (showsSection) details.Add($"セクション{section}");
            if (type == "first") details.Add("先頭ページ");
            if (type == "even") details.Add("偶数ページ");
            var label = (kind == "header" ? "ヘッダー" : "フッター") + (details.Count > 0 ? $"（{string.Join("、", details)}）" : "");
            AddPart(items, link.Target, label);
        }
    }

    private void AddNotes(List<DocItem> items, string? part, string label)
    {
        if (part is not null) AddPart(items, part, label);
    }

    /// <summary>文字があるときだけ、見出しを付けて加える。壊れていても、ほかの部分は比べられるようにする。</summary>
    private void AddPart(List<DocItem> items, string part, string label)
    {
        List<DocItem> added = [];
        try
        {
            using var reader = _package.OpenPart(part);
            if (reader is null) return;
            new PartReader(this, reader, part).ReadAll(added);
        }
        catch (Exception ex) when (OfficePackage.IsBroken(ex))
        {
            _notes.Add(new ReadNote(NoteKind.UnreadablePart, label));
            return;
        }

        if (added.TrueForAll(i => i.IsBlank)) return;
        items.Add(DocItem.CreateLabel(label));
        items.AddRange(added);
    }

    private bool UsesEvenHeaders(string? part)
    {
        using var reader = part is null ? null : _package.OpenPart(part);
        while (reader?.Read() == true)
        {
            if (reader is { NodeType: XmlNodeType.Element, LocalName: "evenAndOddHeaders" }) return reader.IsOn();
        }

        return false;
    }

    // ---- 段落番号とスタイル ----

    /// <summary>番号は表示に使うだけなので、壊れていても比較は続ける。</summary>
    private Numbering ReadNumbering(string? part)
    {
        try
        {
            using var reader = part is null ? null : _package.OpenPart(part);
            return Numbering.Read(reader);
        }
        catch (Exception ex) when (OfficePackage.IsBroken(ex))
        {
            return Numbering.Read(null);
        }
    }

    /// <summary>スタイルごとの、見出しの階層と番号を読む。指定がなければ、元になるスタイルから引き継ぐ。</summary>
    private Dictionary<string, ParagraphStyle> ReadStyles(string? part)
    {
        var levels = new Dictionary<string, int?>();
        var lists = new Dictionary<string, int>();
        var listLevels = new Dictionary<string, int>();
        var parents = new Dictionary<string, string>();
        using var reader = part is null ? null : _package.OpenPart(part);
        var style = "";
        while (reader?.Read() == true)
        {
            if (reader.NodeType != XmlNodeType.Element) continue;
            switch (reader.LocalName)
            {
                case "style":
                    style = reader.GetLocalAttribute("styleId") ?? "";
                    levels.TryAdd(style, null);
                    break;
                case "name" when style.Length > 0:
                    levels[style] ??= GetLevelOfName(reader.GetLocalAttribute("val") ?? "");
                    break;
                case "basedOn" when style.Length > 0:
                    parents[style] = reader.GetLocalAttribute("val") ?? "";
                    break;
                case "outlineLvl" when style.Length > 0:
                    levels[style] = ParseOutlineLevel(reader);
                    break;
                case "numId" when ParseNumber(reader) is { } list:
                    lists[style] = list;
                    break;
                case "ilvl" when ParseNumber(reader) is { } level:
                    listLevels[style] = level;
                    break;
            }
        }

        var result = new Dictionary<string, ParagraphStyle>();
        foreach (var name in levels.Keys)
        {
            var chain = GetAncestors(name, parents);
            var heading = chain.Select(s => levels.GetValueOrDefault(s)).FirstOrDefault(l => l is not null) ?? 0;
            result[name] = new ParagraphStyle(heading, FindNumber(chain));
        }

        return result;

        NumberReference FindNumber(List<string> chain)
        {
            if (chain.Find(lists.ContainsKey) is not { } owner) return default;
            var level = chain.Find(listLevels.ContainsKey) is { } source ? listLevels[source] : _numbering.FindLevel(lists[owner], owner);
            return new NumberReference(lists[owner], level);
        }
    }

    /// <summary>自分と、元になるスタイルを順に並べる。</summary>
    private static List<string> GetAncestors(string style, Dictionary<string, string> parents)
    {
        const int maxCount = 20; // 元のスタイルが輪になっている壊れたファイルで、止まらなくなるのを防ぐ
        var result = new List<string> { style };
        while (result.Count < maxCount && parents.TryGetValue(result[^1], out var parent)) result.Add(parent);
        return result;
    }

    private static int? ParseNumber(XmlReader reader) =>
        int.TryParse(reader.GetLocalAttribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>Wordに初めからあるスタイルの名前（どの言語でも英語で保存される）から、階層を求める。</summary>
    private static int? GetLevelOfName(string name)
    {
        if (name.Equals("title", StringComparison.OrdinalIgnoreCase)) return 1;
        return name.StartsWith("heading ", StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(8), out var level) && level is >= 1 and <= 9 ? level : null;
    }

    /// <summary>アウトラインの階層。0から8が見出しで、9は本文を表す。</summary>
    private static int ParseOutlineLevel(XmlReader reader) =>
        int.TryParse(reader.GetLocalAttribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 8 ? value + 1 : 0;

    /// <summary>部品1つ（本文、ヘッダーなど）を読む。</summary>
    private sealed class PartReader(DocxReader owner, XmlReader reader, string part)
    {
        private Numbering.Counter _counter = new(owner._numbering);

        /// <summary>次に出てくる段落が、部品の中で何番目か。</summary>
        private int _paragraph;

        /// <summary>読んでいるセルの、横に結合した列の数と、変更履歴で削除されたか。</summary>
        private (int Span, bool IsDeleted) _cell;

        /// <summary>段落の区切りが削除されていて、次の段落につながる文字。</summary>
        private readonly record struct JoinedText(StringBuilder Text, int First);

        public void ReadAll(List<DocItem> items)
        {
            if (reader.MoveToContent() == XmlNodeType.Element) ReadBlocks(items);
        }

        /// <summary>今の要素の中にある段落と表を、順に読む。</summary>
        private void ReadBlocks(List<DocItem> items)
        {
            JoinedText? joined = null;
            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "p":
                        joined = ReadParagraph(items, joined);
                        break;
                    case "tbl":
                        Flush();
                        ReadTable(items);
                        break;
                    case "tcPr":
                        ReadCellProperties();
                        break;
                    case "sectPr":
                        ReadSection();
                        break;
                    case "footnote" or "endnote" when reader.GetLocalAttribute("type") is not (null or "normal"): // 本文との区切り線
                    case "Fallback" or "del" or "moveFrom" or "sdtPr" or "sdtEndPr":
                        reader.SkipContent();
                        break;
                }
            }

            Flush();

            void Flush()
            {
                if (joined is { Text.Length: > 0 } rest) items.Add(CreateParagraph(rest, _paragraph, 0, ""));
                joined = null;
            }
        }

        private DocItem CreateParagraph(JoinedText text, int next, int level, string number)
        {
            var cell = new DocCell(text.Text.ToString(), 1, new SourceRange(part, text.First, next - text.First));
            if (number.Length > 0) cell = cell with { Numbers = [new ParagraphNumber(number, 0, cell.Text.Length)] };
            return new DocItem(DocItemKind.Paragraph, [cell], level);
        }

        // ---- 段落 ----

        /// <summary>段落を読む。段落の区切りが削除されているときは、次の段落につなぐ文字を返す。</summary>
        private JoinedText? ReadParagraph(List<DocItem> items, JoinedText? joined)
        {
            if ((_paragraph & 255) == 0) owner._cancel.ThrowIfCancellationRequested();
            var result = joined ?? new JoinedText(new StringBuilder(), _paragraph);
            var text = result.Text;
            var next = ++_paragraph;
            var (level, isMarkDeleted, number) = (0, false, "");
            List<DocItem> shapes = [];

            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "pPr":
                        (level, isMarkDeleted, number) = ReadParagraphProperties();
                        break;
                    case "t":
                        reader.ReadTextTo(text);
                        break;
                    case "tab":
                        text.Append('\t');
                        break;
                    case "br" when reader.GetLocalAttribute("type") is not ("page" or "column"):
                    case "cr":
                        text.Append('\n');
                        break;
                    case "noBreakHyphen":
                        text.Append('-');
                        break;
                    case "sym":
                        if (int.TryParse(reader.GetLocalAttribute("char"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)
                            && code is (> 0 and < 0xD800) or (>= 0xE000 and <= 0xFFFF)) text.Append((char)code);
                        break;
                    case "blip" or "imagedata" or "chart" or "relIds": // 画像、古い形式の画像、グラフ、SmartArt
                        owner._pictureCount++;
                        break;
                    case "txbxContent":
                        var outer = _counter; // 図形の中の番号は、本文とは別に数える
                        _counter = new Numbering.Counter(owner._numbering);
                        ReadBlocks(shapes);
                        _counter = outer;
                        break;

                    // 削除された文字、項目の計算式、図形の古い書き方、ふりがな、書式は読まない
                    case "del" or "moveFrom" or "delText" or "instrText" or "delInstrText" or "Fallback" or "rt" or "rubyPr" or "rPr" or "sdtPr" or "sdtEndPr":
                        reader.SkipContent();
                        break;
                }
            }

            if (!isMarkDeleted) items.Add(CreateParagraph(result, next, level, number));
            if (shapes.Exists(i => !i.IsBlank))
            {
                items.Add(DocItem.CreateLabel("［図形］") with { IsInShape = true });
                items.AddRange(shapes.Select(i => i with { IsInShape = true }));
            }

            return isMarkDeleted ? result : null;
        }

        private (int Level, bool IsMarkDeleted, string Number) ReadParagraphProperties()
        {
            var style = default(ParagraphStyle);
            var own = default(NumberReference);
            int? ownLevel = null;
            var isMarkDeleted = false;
            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "pStyle":
                        style = owner._styles.GetValueOrDefault(reader.GetLocalAttribute("val") ?? "");
                        break;
                    case "outlineLvl":
                        ownLevel = ParseOutlineLevel(reader);
                        break;
                    case "numId":
                        own = own with { List = ParseNumber(reader) };
                        break;
                    case "ilvl":
                        own = own with { Level = ParseNumber(reader) };
                        break;
                    case "del" or "moveFrom": // 段落の区切りそのものの削除
                        isMarkDeleted = true;
                        break;
                    case "sectPr":
                        ReadSection();
                        break;
                    case "pPrChange" or "rPrChange": // 変更前の書式
                        reader.SkipContent();
                        break;
                }
            }

            // 削除された段落は数えない。番号の指定は、段落、スタイルの順に優先する
            var number = own.List is null ? new NumberReference(style.Number.List, own.Level ?? style.Number.Level) : own;
            var text = isMarkDeleted || _cell.IsDeleted || number.List is not { } list ? "" : _counter.MoveNext(list, number.Level ?? 0);
            return (ownLevel ?? style.HeadingLevel, isMarkDeleted, text);
        }

        private void ReadSection()
        {
            var section = ++owner._sectionCount;
            var references = new List<(int Section, string Kind, string Type, string Id)>();
            var usesFirst = false;
            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "headerReference" or "footerReference" when reader.GetRelationshipId() is { } id:
                        references.Add((section, name == "headerReference" ? "header" : "footer", reader.GetLocalAttribute("type") ?? "default", id));
                        break;
                    case "titlePg":
                        usesFirst = reader.IsOn();
                        break;
                    case "sectPrChange":
                        reader.SkipContent();
                        break;
                }
            }

            owner._headers.AddRange(references.Where(r => r.Type != "first" || usesFirst).OrderByDescending(r => r.Kind)); // ヘッダー、フッターの順
        }

        // ---- 表 ----

        private void ReadTable(List<DocItem> items)
        {
            var columns = new List<double>();
            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "gridCol":
                        columns.Add(double.TryParse(reader.GetLocalAttribute("w"), NumberStyles.Float, CultureInfo.InvariantCulture, out var width) ? width : 0);
                        break;
                    case "tr":
                        if (ReadRow(columns) is { } row) items.Add(row);
                        break;
                    case "tblPr" or "tblGridChange" or "del" or "sdtPr" or "sdtEndPr":
                        reader.SkipContent();
                        break;
                }
            }
        }

        /// <summary>表の1行を読む。変更履歴で削除された行ではnullを返す。</summary>
        private DocItem? ReadRow(List<double> columns)
        {
            var cells = new List<(DocCell Cell, int Span)>();
            var isDeleted = false;
            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "tc":
                        if (ReadCell(isDeleted) is { } cell) cells.Add(cell);
                        break;
                    case "del": // 行の設定（trPr）の中にある、行の削除の印
                        isDeleted = true;
                        break;
                    case "trPrChange" or "tblPrEx" or "sdtPr" or "sdtEndPr":
                        reader.SkipContent();
                        break;
                }
            }

            return isDeleted || cells.Count == 0 ? null : TableRow.Create(cells, columns);
        }

        /// <summary>セルを読む。中の段落、図形、表の文字は、改行でつなぐ。変更履歴で削除されたセルではnullを返す。</summary>
        /// <param name="isDeleted">行ごと削除されているか。</param>
        private (DocCell Cell, int Span)? ReadCell(bool isDeleted)
        {
            var first = _paragraph;
            var outer = _cell; // セルの中に、さらに表があることがある
            _cell = (1, isDeleted || outer.IsDeleted);
            var items = new List<DocItem>();
            ReadBlocks(items);
            var (span, isCellDeleted) = _cell;
            _cell = outer;
            if (isCellDeleted) return null;

            var texts = items.Where(i => i.Kind != DocItemKind.Label).SelectMany(i => i.Cells);
            return (DocCell.Join(texts, new SourceRange(part, first, _paragraph - first)), span);
        }

        private void ReadCellProperties()
        {
            foreach (var name in reader.ReadElements())
            {
                if (name == "gridSpan" && int.TryParse(reader.GetLocalAttribute("val"), out var span) && span is > 0 and < 1000) _cell.Span = span;
                else if (name == "cellDel") _cell.IsDeleted = true;
                else if (name == "tcPrChange") reader.SkipContent();
            }
        }
    }
}
