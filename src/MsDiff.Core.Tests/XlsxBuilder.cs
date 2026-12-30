using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace MsDiff.Core.Tests;

/// <summary>テスト用の.xlsxを作る。業務のファイルは使わない。</summary>
internal sealed class XlsxBuilder
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    private readonly List<(string Name, string Xml, string State)> _sheets = [];

    /// <summary>シートの番号ごとの、図形の部品の中身。</summary>
    private readonly Dictionary<int, string> _drawings = [];

    public string SharedStringsXml { get; set; } = "";
    public string StylesXml { get; set; } = "";
    public string ThemeXml { get; set; } = "";
    public string WorkbookProperties { get; set; } = "";
    public string SheetNamespace { get; set; } = Main;

    /// <summary>値の並びからシートを作る。文字列、数値、真偽値、nullを渡せる。</summary>
    public XlsxBuilder AddSheet(string name, params object?[][] rows)
    {
        var xml = new StringBuilder("<sheetData>");
        for (var r = 0; r < rows.Length; r++)
        {
            xml.Append(CultureInfo.InvariantCulture, $"<row r=\"{r + 1}\">");
            for (var c = 0; c < rows[r].Length; c++)
            {
                var at = $"{ColumnName(c)}{r + 1}";
                xml.Append(rows[r][c] switch
                {
                    null => "",
                    string s => $"<c r=\"{at}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(s)}</t></is></c>",
                    bool b => $"<c r=\"{at}\" t=\"b\"><v>{(b ? 1 : 0)}</v></c>",
                    var n => string.Create(CultureInfo.InvariantCulture, $"<c r=\"{at}\"><v>{n}</v></c>"),
                });
            }

            xml.Append("</row>");
        }

        return AddSheetXml(name, xml.Append("</sheetData>").ToString());
    }

    /// <summary>最後に加えたシートに、図形を置く。</summary>
    public XlsxBuilder AddShapes(params string[] anchors)
    {
        _drawings[_sheets.Count - 1] = string.Concat(anchors);
        return this;
    }

    /// <summary>文字の入った四角形。位置は、左上と右下のセルの番号（0から数える）で指定する。</summary>
    public static string Shape(string name, string text, int row, int column, int bottom, int right, bool isFilled = true) =>
        $"<xdr:twoCellAnchor>{Marker("from", row, column)}{Marker("to", bottom, right)}{ShapeBody(name, text, isFilled)}<xdr:clientData/></xdr:twoCellAnchor>";

    public static string Marker(string kind, int row, int column) =>
        $"<xdr:{kind}><xdr:col>{column}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{row}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:{kind}>";

    /// <param name="transform">グループの中での位置（<c>a:xfrm</c>）。</param>
    public static string ShapeBody(string name, string text, bool isFilled = true, string transform = "") =>
        $"<xdr:sp><xdr:nvSpPr><xdr:cNvPr id=\"2\" name=\"{name}\"/></xdr:nvSpPr><xdr:spPr>{transform}{(isFilled ? "<a:solidFill><a:srgbClr val=\"FFFFFF\"/></a:solidFill>" : "<a:noFill/>")}<a:ln><a:solidFill/></a:ln></xdr:spPr>"
        + $"<xdr:txBody><a:bodyPr anchor=\"ctr\"/>{string.Concat(text.Split('\n').Select(t => $"<a:p><a:r><a:rPr sz=\"1100\"/><a:t>{SecurityElement.Escape(t)}</a:t></a:r></a:p>"))}</xdr:txBody></xdr:sp>";

    /// <summary>シートの中身のXMLを直接指定する。</summary>
    public XlsxBuilder AddSheetXml(string name, string xml, string state = "visible")
    {
        _sheets.Add((name, xml, state));
        return this;
    }

    public string Save(TestFiles files, string name = "book.xlsx")
    {
        var path = files.GetPath(name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Write(zip, "_rels/.rels", $"<Relationships xmlns=\"{PackageRel}\"><Relationship Id=\"rId1\" Type=\"{Rel}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");

        var book = new StringBuilder($"<workbook xmlns=\"{SheetNamespace}\" xmlns:r=\"{Rel}\">{WorkbookProperties}<sheets>");
        var links = new StringBuilder($"<Relationships xmlns=\"{PackageRel}\">");
        for (var i = 0; i < _sheets.Count; i++)
        {
            book.Append($"<sheet name=\"{SecurityElement.Escape(_sheets[i].Name)}\" sheetId=\"{i + 1}\" state=\"{_sheets[i].State}\" r:id=\"s{i + 1}\"/>");
            links.Append($"<Relationship Id=\"s{i + 1}\" Type=\"{Rel}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
            Write(zip, $"xl/worksheets/sheet{i + 1}.xml", $"<worksheet xmlns=\"{SheetNamespace}\">{_sheets[i].Xml}</worksheet>");
            if (!_drawings.TryGetValue(i, out var drawing)) continue;
            Write(zip, $"xl/worksheets/_rels/sheet{i + 1}.xml.rels", $"<Relationships xmlns=\"{PackageRel}\"><Relationship Id=\"rId1\" Type=\"{Rel}/drawing\" Target=\"../drawings/drawing{i + 1}.xml\"/></Relationships>");
            Write(zip, $"xl/drawings/drawing{i + 1}.xml", $"<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">{drawing}</xdr:wsDr>");
        }

        if (SharedStringsXml.Length > 0)
        {
            links.Append($"<Relationship Id=\"ss\" Type=\"{Rel}/sharedStrings\" Target=\"/xl/sharedStrings.xml\"/>");
            Write(zip, "xl/sharedStrings.xml", $"<sst xmlns=\"{SheetNamespace}\">{SharedStringsXml}</sst>");
        }

        if (StylesXml.Length > 0)
        {
            links.Append($"<Relationship Id=\"st\" Type=\"{Rel}/styles\" Target=\"styles.xml\"/>");
            Write(zip, "xl/styles.xml", $"<styleSheet xmlns=\"{SheetNamespace}\">{StylesXml}</styleSheet>");
        }

        if (ThemeXml.Length > 0)
        {
            links.Append($"<Relationship Id=\"th\" Type=\"{Rel}/theme\" Target=\"theme/theme1.xml\"/>");
            Write(zip, "xl/theme/theme1.xml", ThemeXml);
        }

        Write(zip, "xl/workbook.xml", book.Append("</sheets></workbook>").ToString());
        Write(zip, "xl/_rels/workbook.xml.rels", links.Append("</Relationships>").ToString());
        return path;
    }

    private static void Write(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + xml);
    }

    private static string ColumnName(int column) =>
        column < 26 ? ((char)('A' + column)).ToString() : ColumnName(column / 26 - 1) + (char)('A' + column % 26);
}

/// <summary>テストごとの作業用フォルダ。終わったら消す。</summary>
internal sealed class TestFiles : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("msdiff-test-");

    public string GetPath(string name) => Path.Combine(_folder.FullName, name);

    /// <summary>フォルダごと消す。ブラウザの部品やOfficeは、終了した後もしばらくファイルを開いていることがあるので、失敗したら何度か試す。</summary>
    public void Dispose()
    {
        for (var i = 0; ; i++)
        {
            try
            {
                _folder.Delete(recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && i < 50)
            {
                Thread.Sleep(100);
            }
        }
    }
}
