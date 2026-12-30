using System.IO.Compression;
using System.Security;
using System.Text;

namespace MsDiff.Core.Tests;

/// <summary>テスト用の.pptxを作る。業務のファイルは使わない。</summary>
internal sealed class PptxBuilder
{
    private const string Main = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string ContentType = "application/vnd.openxmlformats-officedocument.presentationml";
    private const string Namespaces = $"xmlns:p=\"{Main}\" xmlns:a=\"{Drawing}\" xmlns:r=\"{Rel}\" xmlns:mc=\"{Compatibility}\"";

    private readonly List<(string Shapes, string? Notes, bool IsHidden)> _slides = [];

    /// <param name="title">タイトル。nullなら、タイトルの図形を作らない。</param>
    /// <param name="shapes">図形のXML。<see cref="Shape"/> などで作る。</param>
    public PptxBuilder AddSlide(string? title, params string[] shapes) => AddSlide(title, null, false, shapes);

    public PptxBuilder AddSlide(string? title, string? notes, bool isHidden, params string[] shapes)
    {
        _slides.Add(((title is null ? "" : Placeholder("title", "タイトル 1", title)) + string.Concat(shapes), notes, isHidden));
        return this;
    }

    /// <summary>文字の入った図形。段落ごとに文字を渡す。</summary>
    public static string Shape(string name, params string[] paragraphs) => ShapeXml(name, [.. paragraphs.Select(t => Paragraph(t))]);

    /// <param name="paragraphs">段落のXML。<see cref="Paragraph"/> で作る。</param>
    public static string ShapeXml(string name, params string[] paragraphs) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"{name}\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/>{string.Concat(paragraphs)}</p:txBody></p:sp>";

    /// <summary>スライドのひな形で決められた役割の図形。</summary>
    public static string Placeholder(string type, string name, params string[] paragraphs) =>
        $"<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"{name}\"/><p:cNvSpPr/><p:nvPr><p:ph type=\"{type}\"/></p:nvPr></p:nvSpPr><p:spPr/><p:txBody><a:bodyPr/>{string.Concat(paragraphs.Select(t => Paragraph(t)))}</p:txBody></p:sp>";

    /// <param name="level">箇条書きの深さ。</param>
    /// <param name="bullet">自動の番号などの、箇条書きの設定のXML。</param>
    public static string Paragraph(string text, int level = 0, string bullet = "") =>
        $"<a:p><a:pPr lvl=\"{level}\">{bullet}</a:pPr>{string.Join("<a:br/>", text.Split('\n').Select(t => $"<a:r><a:rPr lang=\"ja-JP\"/><a:t>{SecurityElement.Escape(t)}</a:t></a:r>"))}</a:p>";

    public static string Group(string name, params string[] shapes) =>
        $"<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\"9\" name=\"{name}\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>{string.Concat(shapes)}</p:grpSp>";

    /// <param name="widths">列の幅。</param>
    public static string Table(string name, int[] widths, params string[][] rows) => TableXml(name, widths,
        string.Concat(rows.Select(r => $"<a:tr h=\"370840\">{string.Concat(r.Select(c => $"<a:tc><a:txBody><a:bodyPr/>{Paragraph(c)}</a:txBody></a:tc>"))}</a:tr>")));

    public static string TableXml(string name, int[] widths, string rows) =>
        $"<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"4\" name=\"{name}\"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr><p:xfrm/><a:graphic><a:graphicData uri=\"{Drawing}/table\">"
        + $"<a:tbl><a:tblPr/><a:tblGrid>{string.Concat(widths.Select(w => $"<a:gridCol w=\"{w}\"/>"))}</a:tblGrid>{rows}</a:tbl></a:graphicData></a:graphic></p:graphicFrame>";

    public string Save(TestFiles files, string name = "slides.pptx")
    {
        var path = files.GetPath(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Write(zip, "_rels/.rels", Relationships(("rId1", "officeDocument", "ppt/presentation.xml")));

        // 部品の名前の順番と、表示する順番が違うファイルにする
        string GetFile(int index) => $"slide{_slides.Count - index}.xml";
        var ids = string.Concat(_slides.Select((_, i) => $"<p:sldId id=\"{256 + i}\" r:id=\"s{i}\"/>"));
        Write(zip, "ppt/presentation.xml", $"<p:presentation {Namespaces}><p:sldIdLst>{ids}</p:sldIdLst><p:sldSz cx=\"12192000\" cy=\"6858000\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
        Write(zip, "ppt/_rels/presentation.xml.rels", Relationships([.. _slides.Select((_, i) => ($"s{i}", "slide", $"slides/{GetFile(i)}"))]));
        for (var i = 0; i < _slides.Count; i++)
        {
            var (shapes, notes, isHidden) = _slides[i];
            Write(zip, $"ppt/slides/{GetFile(i)}", $"<p:sld {Namespaces}{(isHidden ? " show=\"0\"" : "")}><p:cSld><p:spTree>{Tree}{shapes}</p:spTree></p:cSld></p:sld>");
            if (notes is null) continue;
            Write(zip, $"ppt/slides/_rels/{GetFile(i)}.rels", Relationships(("rId1", "notesSlide", $"../notesSlides/notes{i}.xml")));
            Write(zip, $"ppt/notesSlides/notes{i}.xml", $"<p:notes {Namespaces}><p:cSld><p:spTree>{Tree}{Placeholder("sldImg", "スライド イメージ 1", "")}{Placeholder("body", "ノート 2", notes)}{Placeholder("sldNum", "番号 3", $"{i + 1}")}</p:spTree></p:cSld></p:notes>");
        }

        var types = string.Concat(_slides.Select((s, i) => $"<Override PartName=\"/ppt/slides/{GetFile(i)}\" ContentType=\"{ContentType}.slide+xml\"/>"
            + (s.Notes is null ? "" : $"<Override PartName=\"/ppt/notesSlides/notes{i}.xml\" ContentType=\"{ContentType}.notesSlide+xml\"/>")));
        Write(zip, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + $"<Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/ppt/presentation.xml\" ContentType=\"{ContentType}.presentation.main+xml\"/>{types}</Types>");
        return path;
    }

    private const string Tree = "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>";

    private static string Relationships(params (string Id, string Type, string Target)[] links) =>
        $"<Relationships xmlns=\"{PackageRel}\">{string.Concat(links.Select(l => $"<Relationship Id=\"{l.Id}\" Type=\"{Rel}/{l.Type}\" Target=\"{l.Target}\"/>"))}</Relationships>";

    private static void Write(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + xml);
    }
}
