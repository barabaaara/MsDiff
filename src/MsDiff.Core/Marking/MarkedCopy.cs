using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Marking;

/// <summary>差分のすぐ前にある、位置の目印。</summary>
/// <param name="Difference">すぐ前の項目も差分のとき、その番号。その差分の色を目印にする。それ以外では-1。</param>
/// <param name="Number">目印の番号。文書の先頭から順に0、1、2…と付ける。</param>
public readonly record struct MarkAnchor(int Difference, int Number);

/// <summary>色を付けた作業用コピー。</summary>
/// <param name="Anchors">この側に違いのない差分の、位置の目印。見つからなかった差分は含まない。</param>
public sealed record MarkResult(MarkColors Colors, IReadOnlyDictionary<int, MarkAnchor> Anchors);

/// <summary>
/// 元のファイルから、差分に色を付けた作業用コピーを作る。元のファイルは変えない。
/// あわせて、変更履歴の承諾、外部リンクの無効化など、そのまま表示できる状態に整える。
/// </summary>
public sealed partial class MarkedCopy
{
    private readonly OfficePackage _package;
    private readonly FileKind _kind;
    private readonly MarkPlan _plan;
    private readonly MarkColors _colors;
    private readonly CancellationToken _cancel;
    private readonly string _mainPart;

    /// <summary>本文から直接つながっている部品の種類（headerなど）。</summary>
    private readonly Dictionary<string, string> _partTypes;
    private readonly Dictionary<string, List<(MarkRange Range, int Difference)>> _marksByPart;
    private readonly Dictionary<int, MarkAnchor> _anchors = [];

    private MarkedCopy(OfficePackage package, FileKind kind, MarkPlan plan, uint color, CancellationToken cancel)
    {
        _package = package;
        _kind = kind;
        _plan = plan;
        _cancel = cancel;
        _mainPart = package.GetMainPart(kind == FileKind.Word ? "word/document.xml" : "ppt/presentation.xml");
        _partTypes = package.ReadRelationships(_mainPart).Values.DistinctBy(l => l.Target, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(l => l.Target, l => l.Type, StringComparer.OrdinalIgnoreCase);
        _colors = new MarkColors(color, plan.Marks.Length, FindUsedColors());
        _marksByPart = plan.Marks.SelectMany((ranges, i) => ranges.Select(r => (Range: r, Difference: i)))
            .GroupBy(m => m.Range.Source.Part, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
    }

    /// <param name="color">差分の色（0xRRGGBB）。</param>
    public static MarkResult Create(string source, string target, FileKind kind, MarkPlan plan, uint color, CancellationToken cancel = default) =>
        OfficePackage.Read(source, package =>
        {
            var copy = new MarkedCopy(package, kind, plan, color, cancel);
            copy.Write(target);
            return new MarkResult(copy._colors, copy._anchors);
        });

    private void Write(string target)
    {
        // 一時的に使うだけなので、圧縮しないで速さを優先する
        using var archive = new ZipArchive(new FileStream(target, FileMode.CreateNew, FileAccess.Write), ZipArchiveMode.Create);
        foreach (var name in _package.PartNames)
        {
            _cancel.ThrowIfCancellationRequested();
            if (name.EndsWith('/')) continue; // フォルダだけの項目
            using var output = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
            if (Edit(name) is { } document)
            {
                using var writer = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CheckCharacters = false });
                document.Save(writer);
                continue;
            }

            using var input = _package.OpenStream(name);
            input.CopyTo(output);
        }
    }

    /// <summary>書き換えが必要な部品だけ、書き換えた内容を返す。</summary>
    private XDocument? Edit(string name)
    {
        if (name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) return EditRelationships(name);
        if (!name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return null;
        return _kind == FileKind.Word ? EditWord(name) : EditPresentation(name);
    }

    private XDocument? EditWord(string name)
    {
        var type = _partTypes.GetValueOrDefault(name);
        if (type == "settings")
        {
            // 開くときに確認画面が出たり、ほかのファイルを読みに行ったりする設定
            return Load(name) is { } settings ? RemoveElements(settings, "trackRevisions", "documentProtection", "writeProtection", "mailMerge", "attachedTemplate", "updateFields") : null;
        }

        var isMain = name.Equals(_mainPart, StringComparison.OrdinalIgnoreCase);
        if (!isMain && type is not ("header" or "footer" or "footnotes" or "endnotes")) return null;
        if (Load(name) is not { Root: { } root } document) return null;
        var paragraphs = SourceParagraphs.Find(root, _kind);
        Mark(name, paragraphs);
        if (isMain) AddAnchors(name, paragraphs);
        RevisionAcceptor.Accept(root);
        return document;
    }

    private XDocument? EditPresentation(string name)
    {
        if (name.Equals(_mainPart, StringComparison.OrdinalIgnoreCase)) return Load(name) is { } main ? RemoveElements(main, "modifyVerifier") : null;
        if (_partTypes.GetValueOrDefault(name) != "slide") return null;
        if (Load(name) is not { Root: { } root } document) return null;
        Mark(name, SourceParagraphs.Find(root, _kind));
        root.Attribute("show")?.Remove(); // 非表示スライドは、そのままではPDFに出力されない
        return document;
    }

    /// <summary>部品を読む。壊れているときはnullを返し、元のまま写す。</summary>
    private XDocument? Load(string name)
    {
        try
        {
            using var reader = _package.OpenPart(name);
            return reader is null ? null : XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (Exception ex) when (OfficePackage.IsBroken(ex))
        {
            return null;
        }
    }

    private static XDocument RemoveElements(XDocument document, params string[] names)
    {
        document.Descendants().Where(e => names.Contains(e.Name.LocalName)).Remove();
        return document;
    }

    /// <summary>
    /// 外部のファイルへのリンクを、存在しない相手に変える（N-12）。リンクそのものを消すと、参照している側が壊れていることになる。
    /// 「NULL」は、Office自身が、リンク切れの画像に使う書き方。
    /// </summary>
    private XDocument? EditRelationships(string name)
    {
        if (Load(name) is not { Root: { } root } document) return null;
        var links = root.Elements().Where(e => e.Attribute("TargetMode")?.Value == "External" && e.Attribute("Type")?.Value.EndsWith("/hyperlink", StringComparison.Ordinal) == false).ToList();
        foreach (var link in links) link.SetAttributeValue("Target", "NULL");
        return links.Count > 0 ? document : null;
    }

    // ---- 色付け ----

    private void Mark(string name, List<List<XElement>> paragraphs)
    {
        foreach (var (range, difference) in _marksByPart.GetValueOrDefault(name) ?? [])
        {
            var targets = paragraphs.Skip(range.Source.First).Take(range.Source.Count).SelectMany(p => p).ToList();
            if (!range.IncludesShapes && targets.Count > 1) targets.RemoveAll(p => p.Ancestors().Any(targets.Contains)); // 図形の中の段落は、別の項目として比べている
            foreach (var paragraph in targets) RunMarker.Mark(paragraph, _kind, _colors.GetColor(difference));
        }
    }

    /// <summary>この側に違いのない差分のために、すぐ前にある項目へ、見えない目印を付ける。</summary>
    private void AddAnchors(string name, List<List<XElement>> paragraphs)
    {
        if (_plan.AnchorCandidates.Count == 0) return;
        var shadedStyles = FindShadedStyles();
        var marked = new Dictionary<int, int>(); // 色を付けた段落と、その差分
        foreach (var (range, difference) in _marksByPart.GetValueOrDefault(name) ?? [])
        {
            for (var i = range.Source.First; i < range.Source.First + range.Source.Count; i++) marked[i] = difference;
        }

        var anchored = new Dictionary<int, int>(); // 目印を付けた段落と、目印の番号
        foreach (var (difference, candidates) in _plan.AnchorCandidates.OrderBy(c => c.Key))
        {
            foreach (var range in candidates.Where(r => r.Part.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                var last = range.First + range.Count - 1;
                if (marked.TryGetValue(last, out var neighbor)) _anchors[difference] = new MarkAnchor(neighbor, -1);
                else if (anchored.TryGetValue(last, out var existing)) _anchors[difference] = new MarkAnchor(-1, existing);
                else if (last < paragraphs.Count && _colors.AnchorCodeCount > 0 && RunMarker.CanAnchor(paragraphs[last][0], shadedStyles))
                {
                    RunMarker.Mark(paragraphs[last][0], _kind, _colors.GetAnchorColor(anchored.Count), keepsText: true);
                    _anchors[difference] = new MarkAnchor(-1, anchored.Count);
                    anchored[last] = anchored.Count;
                }

                if (_anchors.ContainsKey(difference)) break;
            }
        }
    }

    /// <summary>背景色の付いたスタイル。元になるスタイルから引き継ぐものも含む。</summary>
    private HashSet<string> FindShadedStyles()
    {
        var part = _partTypes.FirstOrDefault(p => p.Value == "styles").Key;
        var styles = part is null ? [] : Load(part)?.Root?.Elements().Where(e => e.Name.LocalName == "style").ToList() ?? [];
        var result = styles.Where(s => s.Descendants().Any(e => e.Name.LocalName == "shd" && RunMarker.IsColored(e))).Select(GetId).ToHashSet();
        for (var count = -1; count != result.Count;)
        {
            count = result.Count;
            result.UnionWith(styles.Where(s => result.Contains(s.Child("basedOn")?.GetLocalAttribute("val") ?? "")).Select(GetId));
        }

        return result;

        static string GetId(XElement style) => style.GetLocalAttribute("styleId") ?? "";
    }

    // ---- 使われている色 ----

    private HashSet<uint> FindUsedColors()
    {
        var result = new HashSet<uint>();
        var folder = _mainPart[..(_mainPart.IndexOf('/') + 1)];
        foreach (var name in _package.PartNames.Where(n => n.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
        {
            _cancel.ThrowIfCancellationRequested();
            using var reader = new StreamReader(_package.OpenStream(name));
            var text = reader.ReadToEnd();
            foreach (var match in ColorValue().EnumerateMatches(text))
            {
                result.Add(uint.Parse(text.AsSpan(match.Index + match.Length - 7, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            }
        }

        return result;
    }

    [GeneratedRegex("\"#?[0-9A-Fa-f]{6}\"")]
    private static partial Regex ColorValue();
}
