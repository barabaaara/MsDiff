using System.IO.Compression;
using System.Security;
using System.Text;

namespace MsDiff.Core.Tests;

/// <summary>テスト用の.docxを作る。業務のファイルは使わない。</summary>
internal sealed class DocxBuilder
{
    private const string Main = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml";
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private const string Shape = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";

    private readonly StringBuilder _body = new();
    private readonly List<(string Id, string Type, string Name, string Xml)> _parts = [];
    private string _section = "";

    /// <summary>スタイルに加えるXML。</summary>
    public string ExtraStyles { get; init; } = "";

    /// <summary>見出し1から3と、それを元にした「章題」のスタイルを持つ。</summary>
    private const string Styles = """
        <w:style w:type="paragraph" w:styleId="a"><w:name w:val="Normal"/></w:style>
        <w:style w:type="paragraph" w:styleId="1"><w:name w:val="heading 1"/><w:basedOn w:val="a"/><w:pPr><w:outlineLvl w:val="0"/></w:pPr></w:style>
        <w:style w:type="paragraph" w:styleId="2"><w:name w:val="heading 2"/><w:basedOn w:val="a"/><w:pPr><w:outlineLvl w:val="1"/></w:pPr></w:style>
        <w:style w:type="paragraph" w:styleId="3"><w:name w:val="heading 3"/><w:basedOn w:val="a"/><w:pPr><w:outlineLvl w:val="2"/></w:pPr></w:style>
        <w:style w:type="paragraph" w:styleId="custom"><w:name w:val="章題"/><w:basedOn w:val="2"/></w:style>
        """;

    /// <summary>段落を加える。文字の中のタブと改行は、Wordの書き方に直す。</summary>
    public DocxBuilder AddParagraph(string text, string? style = null) =>
        AddXml($"<w:p>{(style is null ? "" : $"<w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>")}{Run(text)}</w:p>");

    /// <summary>自動の段落番号が付いた段落を加える。</summary>
    /// <param name="list">番号の並びのID。</param>
    /// <param name="level">階層。0から始まる。</param>
    public DocxBuilder AddNumbered(string text, int list = 1, int level = 0) => AddXml(CreateNumbered(text, list, level));

    public static string CreateNumbered(string text, int list = 1, int level = 0) =>
        $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"{list}\"/></w:numPr></w:pPr>{Run(text)}</w:p>";

    /// <summary>自動の段落番号の付け方を加える。</summary>
    /// <param name="xml">w:abstractNum と w:num の要素。</param>
    public DocxBuilder AddNumbering(string xml)
    {
        AddPart("numbering", $"<w:numbering xmlns:w=\"{Main}\" xmlns:mc=\"{Compatibility}\">{xml}</w:numbering>");
        return this;
    }

    /// <summary>「1.」「1.1」「(a)」の3つの階層を持つ、番号の付け方。IDは1。</summary>
    public const string StandardNumbering = """
        <w:abstractNum w:abstractNumId="0">
        <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1."/></w:lvl>
        <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlText w:val="%1.%2"/></w:lvl>
        <w:lvl w:ilvl="2"><w:start w:val="1"/><w:numFmt w:val="lowerLetter"/><w:lvlText w:val="(%3)"/></w:lvl>
        </w:abstractNum><w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num>
        """;

    public DocxBuilder AddTable(params string[][] rows) => AddTable(null, rows);

    /// <param name="widths">列の幅。省略すると、幅の情報を書かない。</param>
    public DocxBuilder AddTable(int[]? widths, string[][] rows) => AddXml(CreateTable(widths, rows));

    /// <summary>図形を1つ付けた段落を加える。Wordと同じように、新旧2種類の書き方を並べる。</summary>
    public DocxBuilder AddShape(string paragraph, params string[] shapeTexts)
    {
        var content = $"<w:txbxContent>{string.Concat(shapeTexts.Select(t => $"<w:p>{Run(t)}</w:p>"))}</w:txbxContent>";
        return AddXml($"<w:p>{Run(paragraph)}<w:r><mc:AlternateContent><mc:Choice Requires=\"wps\"><w:drawing><wps:wsp><wps:txbx>{content}</wps:txbx></wps:wsp></w:drawing></mc:Choice>"
            + $"<mc:Fallback><w:pict><v:textbox xmlns:v=\"urn:schemas-microsoft-com:vml\">{content}</v:textbox></w:pict></mc:Fallback></mc:AlternateContent></w:r></w:p>");
    }

    public DocxBuilder AddXml(string xml)
    {
        _body.Append(xml);
        return this;
    }

    /// <param name="type">種類。default、first、even のどれか。</param>
    public DocxBuilder AddHeader(string text, string type = "default") => AddHeaderOrFooter("header", "hdr", text, type);

    public DocxBuilder AddFooter(string text, string type = "default") => AddHeaderOrFooter("footer", "ftr", text, type);

    private DocxBuilder AddHeaderOrFooter(string kind, string root, string text, string type)
    {
        var id = AddPart(kind, $"<w:{root} xmlns:w=\"{Main}\"><w:p>{Run(text)}</w:p></w:{root}>");
        _section += $"<w:{kind}Reference w:type=\"{type}\" r:id=\"{id}\"/>";
        return this;
    }

    public DocxBuilder AddFootnotes(params string[] texts)
    {
        AddPart("footnotes", $"<w:footnotes xmlns:w=\"{Main}\"><w:footnote w:type=\"separator\" w:id=\"-1\"><w:p>{Run("区切り線")}</w:p></w:footnote>"
            + string.Concat(texts.Select((t, i) => $"<w:footnote w:id=\"{i + 1}\"><w:p>{Run(t)}</w:p></w:footnote>")) + "</w:footnotes>");
        return this;
    }

    /// <summary>部品を加えて、関係のIDを返す。</summary>
    public string AddPart(string type, string xml)
    {
        var id = $"p{_parts.Count + 1}";
        _parts.Add((id, type, $"{type}{_parts.Count + 1}.xml", xml));
        return id;
    }

    public DocxBuilder AddSectionXml(string xml)
    {
        _section += xml;
        return this;
    }

    /// <summary>文字を、Wordの書き方（ラン）にする。</summary>
    public static string Run(string text)
    {
        var xml = new StringBuilder("<w:r>");
        foreach (var (line, i) in text.Split('\n').Select((l, i) => (l, i)))
        {
            if (i > 0) xml.Append("<w:br/>");
            xml.Append(string.Join("<w:tab/>", line.Split('\t').Select(t => $"<w:t xml:space=\"preserve\">{SecurityElement.Escape(t)}</w:t>")));
        }

        return xml.Append("</w:r>").ToString();
    }

    public static string CreateTable(int[]? widths, string[][] rows) => "<w:tbl><w:tblPr/>"
        + (widths is null ? "" : $"<w:tblGrid>{string.Concat(widths.Select(w => $"<w:gridCol w:w=\"{w}\"/>"))}</w:tblGrid>")
        + string.Concat(rows.Select(r => $"<w:tr>{string.Concat(r.Select(c => $"<w:tc><w:tcPr/><w:p>{Run(c)}</w:p></w:tc>"))}</w:tr>")) + "</w:tbl>";

    public string Save(TestFiles files, string name = "document.docx")
    {
        var path = files.GetPath(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var types = string.Concat(_parts.Select(p => $"<Override PartName=\"/word/{p.Name}\" ContentType=\"{ContentType}.{p.Type}+xml\"/>"));
        Write(zip, "[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
            + $"<Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"{ContentType}.document.main+xml\"/>"
            + $"<Override PartName=\"/word/styles.xml\" ContentType=\"{ContentType}.styles+xml\"/>{types}</Types>");
        Write(zip, "_rels/.rels", $"<Relationships xmlns=\"{PackageRel}\"><Relationship Id=\"rId1\" Type=\"{Rel}/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        Write(zip, "word/document.xml", $"<w:document xmlns:w=\"{Main}\" xmlns:r=\"{Rel}\" xmlns:mc=\"{Compatibility}\" xmlns:wps=\"{Shape}\"><w:body>{_body}<w:sectPr>{_section}</w:sectPr></w:body></w:document>");
        Write(zip, "word/styles.xml", $"<w:styles xmlns:w=\"{Main}\">{Styles}{ExtraStyles}</w:styles>");
        var links = new StringBuilder($"<Relationship Id=\"styles\" Type=\"{Rel}/styles\" Target=\"styles.xml\"/>");
        foreach (var (id, type, part, xml) in _parts)
        {
            links.Append($"<Relationship Id=\"{id}\" Type=\"{Rel}/{type}\" Target=\"{part}\"/>");
            Write(zip, $"word/{part}", xml);
        }

        Write(zip, "word/_rels/document.xml.rels", $"<Relationships xmlns=\"{PackageRel}\">{links}</Relationships>");
        return path;
    }

    private static void Write(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + xml);
    }
}
