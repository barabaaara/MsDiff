using System.Globalization;
using System.Text;
using System.Xml;
using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>
/// .pptx / .pptm を読み、スライドごとに、タイトル、図形の中の段落と表の行、ノートの順に並べる。
/// 図形の順番は、ファイルに書かれた順とする。
/// </summary>
public sealed class PptxReader
{
    private readonly OfficePackage _package;
    private readonly CancellationToken _cancel;
    private readonly List<ReadNote> _notes = [];
    private readonly List<DocItem> _items = [];
    private int _pictureCount;

    private PptxReader(OfficePackage package, CancellationToken cancel)
    {
        _package = package;
        _cancel = cancel;
    }

    public static Document Read(string path, CancellationToken cancel = default) =>
        OfficePackage.Read(path, package => new PptxReader(package, cancel).ReadPresentation());

    private Document ReadPresentation()
    {
        var mainPart = _package.GetMainPart("ppt/presentation.xml");
        var links = _package.ReadRelationships(mainPart);
        var slides = new List<Slide>();
        foreach (var id in ReadSlideIds(mainPart))
        {
            _cancel.ThrowIfCancellationRequested();
            slides.Add(ReadSlide(links.GetValueOrDefault(id).Target, slides.Count + 1));
        }

        if (_pictureCount > 0) _notes.Add(new ReadNote(NoteKind.Picture, "", _pictureCount));
        return new Document(_items, _notes) { Slides = slides };
    }

    /// <summary>スライドの関係のIDを、表示する順に読む。</summary>
    private List<string> ReadSlideIds(string mainPart)
    {
        var result = new List<string>();
        using var reader = _package.OpenRequiredPart(mainPart);
        while (reader.Read())
        {
            if (reader is { NodeType: XmlNodeType.Element, LocalName: "sldId" } && reader.GetRelationshipId() is { } id) result.Add(id);
        }

        return result;
    }

    /// <summary>スライドを読む。壊れていても、ほかのスライドは比べられるようにする。</summary>
    private Slide ReadSlide(string? part, int number)
    {
        DocCell? title = null;
        var isHidden = false;
        List<DocItem> items = [];
        try
        {
            using (var reader = part is null ? null : _package.OpenPart(part))
            {
                if (reader is null || reader.MoveToContent() != XmlNodeType.Element) throw new InvalidDataException();
                isHidden = reader.GetLocalAttribute("show") is "0" or "false";
                title = new PartReader(this, reader, part!).ReadShapes(items);
            }

            items.AddRange(ReadNotes(part!));
        }
        catch (Exception ex) when (OfficePackage.IsBroken(ex))
        {
            _notes.Add(new ReadNote(NoteKind.UnreadablePart, $"スライド{number}"));
        }

        var first = _items.Count;
        title ??= new DocCell("", 1, new SourceRange(part ?? "", 0, 0));
        var label = $"スライド {number}{(isHidden ? "（非表示）" : "")}"; // 番号は、段落番号と同じように表示だけに使う
        _items.Add(new DocItem(DocItemKind.Slide, [title with { Numbers = [new ParagraphNumber(label, 0, title.Text.Length)] }]));
        _items.AddRange(items);
        return new Slide(number, title.Text, isHidden, first, _items.Count - first);
    }

    private List<DocItem> ReadNotes(string slidePart)
    {
        var part = _package.ReadRelationships(slidePart).Values.FirstOrDefault(l => l.Type == "notesSlide").Target;
        using var reader = part is null ? null : _package.OpenPart(part);
        List<DocItem> items = [];
        if (reader?.MoveToContent() == XmlNodeType.Element) new PartReader(this, reader, part!).ReadShapes(items, isNotes: true);
        return items;
    }

    /// <summary>部品1つ（スライドまたはノート）を読む。</summary>
    private sealed class PartReader(PptxReader owner, XmlReader reader, string part)
    {
        /// <summary>次に出てくる段落が、部品の中で何番目か。</summary>
        private int _paragraph;

        /// <summary>図形1つの中身。</summary>
        /// <param name="Placeholder">スライドのひな形で決められた役割。普通の図形ではnull。</param>
        private readonly record struct Shape(string Name, string? Placeholder, List<DocItem> Items);

        /// <summary>文字のある図形を、名前の見出しを付けて加える。戻り値は、スライドのタイトル。</summary>
        /// <param name="isNotes">ノートの部品か。本文の欄だけを読む。</param>
        public DocCell? ReadShapes(List<DocItem> items, bool isNotes = false)
        {
            DocCell? title = null;
            List<DocItem> footers = [];
            foreach (var name in reader.ReadElements()) // グループの中の図形も、同じように順に出てくる
            {
                switch (name)
                {
                    case "sp" or "graphicFrame":
                        var shape = ReadShape();
                        if (!isNotes && title is null && shape.Placeholder is "title" or "ctrTitle") title = CreateTitle(shape.Items);
                        else if (isNotes && shape.Placeholder == "body") AddShape(items, "ノート", shape.Items);
                        else if (!isNotes && shape.Placeholder != "sldNum") AddShape(shape.Placeholder is "ftr" or "dt" ? footers : items, shape.Name, shape.Items);
                        break;
                    case "pic" when !isNotes:
                        owner._pictureCount++;
                        reader.SkipContent();
                        break;
                    case "Fallback" or "extLst": // 新しい図形の、古いPowerPoint向けの書き方
                        reader.SkipContent();
                        break;
                }
            }

            items.AddRange(footers); // 多くのスライドで同じ文字なので、本文の邪魔にならないように最後に置く
            return title;
        }

        private static DocCell? CreateTitle(List<DocItem> items)
        {
            if (items.Count == 0) return null;
            var (first, last) = (items[0].Cells[0].Source, items[^1].Cells[^1].Source);
            return DocCell.Join(items.SelectMany(i => i.Cells), first with { Count = last.First + last.Count - first.First });
        }

        private static void AddShape(List<DocItem> items, string name, List<DocItem> added)
        {
            if (added.TrueForAll(i => i.IsBlank)) return;
            items.Add(DocItem.CreateLabel($"［{(name.Length > 0 ? name : "図形")}］") with { IsInShape = true });
            items.AddRange(added);
        }

        private Shape ReadShape()
        {
            string? shapeName = null, placeholder = null;
            List<DocItem> items = [];
            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "cNvPr":
                        shapeName ??= reader.GetLocalAttribute("name");
                        break;
                    case "ph":
                        placeholder = reader.GetLocalAttribute("type") ?? "obj";
                        break;
                    case "txBody":
                        items.AddRange(ReadParagraphs());
                        break;
                    case "tbl":
                        ReadTable(items);
                        break;
                    case "chart" or "relIds" or "oleObj": // グラフ、SmartArt、埋め込んだ文書
                        owner._pictureCount++;
                        reader.SkipContent();
                        break;
                    case "Fallback" or "extLst":
                        reader.SkipContent();
                        break;
                }
            }

            return new Shape(shapeName ?? "", placeholder, items);
        }

        // ---- 段落 ----

        /// <summary>図形、または表のセル1つの中の段落を読む。</summary>
        private List<DocItem> ReadParagraphs()
        {
            var items = new List<DocItem>();
            var counter = new ListCounter();
            foreach (var name in reader.ReadElements())
            {
                if (name == "p") items.Add(ReadParagraph(counter));
                else if (name == "Fallback") reader.SkipContent();
            }

            return items;
        }

        private DocItem ReadParagraph(ListCounter counter)
        {
            var source = new SourceRange(part, _paragraph++, 1);
            var text = new StringBuilder();
            var level = 0;
            (string Type, int Start)? list = null;
            foreach (var name in reader.ReadElements())
            {
                switch (name)
                {
                    case "pPr":
                        level = Math.Clamp(ParseNumber("lvl") ?? 0, 0, ListCounter.LevelCount - 1);
                        break;
                    case "buAutoNum":
                        list = (reader.GetLocalAttribute("type") ?? "", ParseNumber("startAt") ?? 1);
                        break;
                    case "t":
                        reader.ReadTextTo(text);
                        break;
                    case "br":
                        text.Append('\n');
                        reader.SkipContent();
                        break;

                    // スライド番号と、開くたびに変わる日付は、比べても意味がない
                    case "fld" when reader.GetLocalAttribute("type") is { } type && (type == "slidenum" || type.StartsWith("datetime", StringComparison.Ordinal)):
                    case "Fallback":
                        reader.SkipContent();
                        break;
                }
            }

            text.Replace("_x000B_", "\n"); // 古い形式から変換されたファイルでの、段落の中の改行
            var cell = new DocCell(text.ToString(), 1, source);
            var number = counter.MoveNext(level, list, string.IsNullOrWhiteSpace(cell.Text));
            if (number.Length > 0) cell = cell with { Numbers = [new ParagraphNumber(number, 0, cell.Text.Length)] };
            return new DocItem(DocItemKind.Paragraph, [cell], IsInShape: true, IndentLevel: level);
        }

        private int? ParseNumber(string attribute) =>
            int.TryParse(reader.GetLocalAttribute(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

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
                        var cells = ReadRow();
                        if (cells.Count > 0) items.Add(TableRow.Create(cells, columns));
                        break;
                    case "tblPr" or "extLst":
                        reader.SkipContent();
                        break;
                }
            }
        }

        private List<(DocCell Cell, int Span)> ReadRow()
        {
            var cells = new List<(DocCell Cell, int Span)>();
            foreach (var name in reader.ReadElements())
            {
                if (name != "tc") continue;
                var isMerged = reader.GetLocalAttribute("hMerge") is "1" or "true"; // 左のセルに結合されている
                var span = Math.Clamp(ParseNumber("gridSpan") ?? 1, 1, 1000);
                var first = _paragraph;
                var paragraphs = ReadParagraphs();
                if (!isMerged) cells.Add((DocCell.Join(paragraphs.SelectMany(p => p.Cells), new SourceRange(part, first, _paragraph - first)), span));
            }

            return cells;
        }
    }

    /// <summary>自動の段落番号を数える。番号は、同じ深さの段落が続く間だけ続く。</summary>
    private sealed class ListCounter
    {
        public const int LevelCount = 9;

        private readonly (string Type, int Start, int Value)?[] _levels = new (string, int, int)?[LevelCount];

        /// <summary>次の段落の番号を返す。番号がなければ空の文字列。</summary>
        public string MoveNext(int level, (string Type, int Start)? list, bool isBlank)
        {
            if (isBlank) return ""; // 空の段落には番号が付かず、数えることもない
            for (var i = level + 1; i < LevelCount; i++) _levels[i] = null;
            if (list is not { } current)
            {
                _levels[level] = null;
                return "";
            }

            var value = _levels[level] is { } last && (last.Type, last.Start) == current ? last.Value + 1 : current.Start;
            _levels[level] = (current.Type, current.Start, value);
            return Format(current.Type, value);
        }

        /// <summary>「arabicPeriod」のような種類の名前は、数字の種類と、付ける記号を合わせたもの。</summary>
        private static string Format(string type, int value)
        {
            string Number(string format) => NumberFormats.Format(value, format);
            var number = type switch
            {
                _ when type.StartsWith("alphaLc", StringComparison.Ordinal) => Number("lowerLetter"),
                _ when type.StartsWith("alphaUc", StringComparison.Ordinal) => Number("upperLetter"),
                _ when type.StartsWith("romanLc", StringComparison.Ordinal) => Number("lowerRoman"),
                _ when type.StartsWith("romanUc", StringComparison.Ordinal) => Number("upperRoman"),
                _ when type.StartsWith("circleNum", StringComparison.Ordinal) => Number("decimalEnclosedCircle"),
                _ when type.StartsWith("arabicDb", StringComparison.Ordinal) => Number("decimalFullWidth"),
                _ when type.StartsWith("ea1", StringComparison.Ordinal) => Number("japaneseCounting"),
                _ => Number("decimal"),
            };
            return type switch
            {
                _ when type.EndsWith("ParenBoth", StringComparison.Ordinal) => $"({number})",
                _ when type.EndsWith("ParenR", StringComparison.Ordinal) => $"{number})",
                _ when type.EndsWith("DbPeriod", StringComparison.Ordinal) => $"{number}．",
                _ when type.EndsWith("Period", StringComparison.Ordinal) => $"{number}.",
                _ when type.EndsWith("Minus", StringComparison.Ordinal) => $"{number}-",
                _ => number,
            };
        }
    }
}
