using System.IO.Compression;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class XlsxReaderTests
{
    [TestMethod]
    public void 値の種類ごとに読める()
    {
        using var files = new TestFiles();
        var sheet = XlsxReader.Read(new XlsxBuilder().AddSheetXml("表", """
            <sheetData><row r="1"><c r="A1"><v>1.5</v></c><c r="B1" t="str"><v>文字</v></c><c r="C1" t="b"><v>1</v></c><c r="D1" t="e"><v>#N/A</v></c><c r="E1"/><c r="F1" t="s"><v>0</v></c></row></sheetData>
            """).With(b => b.SharedStringsXml = "<si><t>共有</t></si>").Save(files)).Sheets[0];

        Assert.AreEqual(1, sheet.RowCount);
        Assert.AreEqual(6, sheet.ColumnCount);
        var row = sheet.GetRow(0);
        Assert.AreEqual(1.5, row.GetCell(0).Number);
        Assert.AreEqual("文字", row.GetCell(1).Text);
        Assert.AreEqual(CellKind.Boolean, row.GetCell(2).Kind);
        Assert.AreEqual(CellKind.Error, row.GetCell(3).Kind);
        Assert.IsTrue(row.GetCell(4).IsEmpty);
        Assert.AreEqual("共有", row.GetCell(5).Text);
    }

    [TestMethod]
    public void 共有文字列は書式の区切りをつなぎふりがなを除く()
    {
        using var files = new TestFiles();
        var path = new XlsxBuilder { SharedStringsXml = "<si><r><t>東</t></r><r><t xml:space=\"preserve\">京 </t></r><rPh sb=\"0\" eb=\"2\"><t>トウキョウ</t></rPh><phoneticPr fontId=\"1\"/></si><si><t>一行目_x000D_\n二行目</t></si><si/>" }
            .AddSheetXml("表", "<sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c><c r=\"C1\" t=\"s\"><v>2</v></c></row></sheetData>").Save(files);

        var row = XlsxReader.Read(path).Sheets[0].GetRow(0);
        Assert.AreEqual("東京 ", row.GetCell(0).Text);
        Assert.AreEqual("一行目\n二行目", row.GetCell(1).Text);
        Assert.IsTrue(row.GetCell(2).IsEmpty);
    }

    [TestMethod]
    public void 数式は計算結果を使い結果がなければ数式の文字列にする()
    {
        using var files = new TestFiles();
        var book = XlsxReader.Read(new XlsxBuilder().AddSheetXml("表",
            "<sheetData><row r=\"1\"><c r=\"A1\"><f>1+2</f><v>3</v></c><c r=\"B1\"><f>SUM(A1:A2)</f></c><c r=\"C1\" t=\"str\"><f>\"\"</f><v></v></c></row></sheetData>").Save(files));

        var row = book.Sheets[0].GetRow(0);
        Assert.AreEqual(3, row.GetCell(0).Number);
        Assert.AreEqual("=SUM(A1:A2)", row.GetCell(1).Text);
        Assert.IsTrue(row.GetCell(2).IsEmpty);
        Assert.AreEqual(new ReadNote(NoteKind.FormulaWithoutValue, "表", 1), book.Notes.Single());
    }

    [TestMethod]
    public void 飛んだ行と番号のない行とセルを読める()
    {
        using var files = new TestFiles();
        var sheet = XlsxReader.Read(new XlsxBuilder().AddSheetXml("表",
            "<sheetData><row r=\"3\"><c r=\"B3\"><v>1</v></c><c><v>2</v></c></row><row><c><v>3</v></c></row><row r=\"9\"><c r=\"A9\" s=\"0\"/></row></sheetData>").Save(files)).Sheets[0];

        Assert.AreEqual(4, sheet.RowCount, "書式だけの行は数えない");
        Assert.IsEmpty(sheet.GetRow(0).Cells);
        Assert.AreEqual(2, sheet.GetRow(2).GetCell(2).Number);
        Assert.AreEqual(3, sheet.GetRow(3).GetCell(0).Number);
    }

    [TestMethod]
    public void 結合と列幅と行の高さと非表示を読める()
    {
        using var files = new TestFiles();
        var book = XlsxReader.Read(new XlsxBuilder().AddSheetXml("表", """
            <sheetFormatPr defaultRowHeight="18.75" defaultColWidth="9"/><cols><col min="2" max="3" width="20.5" customWidth="1"/><col min="4" max="4" width="0" hidden="1"/></cols>
            <sheetData><row r="1" ht="30" customHeight="1"><c r="A1"><v>1</v></c></row><row r="2" hidden="1"><c r="A2"><v>1</v></c></row></sheetData>
            <mergeCells count="2"><mergeCell ref="A1:C4"/><mergeCell ref="Z90:Z99"/></mergeCells>
            """, "hidden").Save(files));

        var sheet = book.Sheets[0];
        Assert.IsTrue(sheet.Hidden);
        Assert.AreEqual(new MergeRange(0, 0, 3, 2), sheet.Merges.Single(), "値から離れた結合セルは含めない");
        Assert.AreEqual(4, sheet.RowCount);
        Assert.AreEqual(3, sheet.ColumnCount);
        Assert.AreEqual(20.5, sheet.GetColumn(2)!.Value.Width);
        Assert.IsTrue(sheet.GetColumn(3)!.Value.Hidden);
        Assert.IsNull(sheet.GetColumn(0));
        Assert.AreEqual(30, sheet.GetRow(0).Height);
        Assert.IsTrue(sheet.GetRow(1).Hidden);
        Assert.AreEqual(18.75, sheet.DefaultRowHeight);
    }

    [TestMethod]
    [DataRow("yyyy/m/d", 46021.0, "2025/12/30")]
    [DataRow("[$-411]ggge\"年\"m\"月\"d\"日\";@", 46021.0, "令和7年12月30日")]
    [DataRow("[$-411]ge.m.d", 43585.0, "H31.4.30")]
    [DataRow("[$-411]ge.m.d", 43586.0, "R1.5.1")]
    [DataRow("#,##0", 1234567.6, "1,234,568")]
    [DataRow("0.0%", 0.1234, "12.3%")]
    [DataRow("h:mm", 0.5, "12:00")]
    [DataRow("[h]:mm", 1.5, "36:00")]
    [DataRow("yyyy\"年\"m\"月\"d\"日\"(aaa)", 46021.0, "2025年12月30日(火)")]
    [DataRow("aaaa", 46021.0, "火曜日")]
    [DataRow("0\"aaa\"", 5.0, "5aaa")]
    [DataRow("[$-ja-JP-x-gannen]ggge\"年\"m\"月\"d\"日\";@", 43600.0, "令和元年5月15日")]
    [DataRow("[$-F800]dddd\\,\\ mmmm\\ dd\\,\\ yyyy", 46021.0, "2025年12月30日")]
    [DataRow("ggge\"年\"m\"月\"d\"日\";@", 46021.0, "令和7年12月30日")]
    [DataRow("General", 1234.5, "1234.5")]
    [DataRow("0_);[Red]\\(0\\)", -5.0, "(5)")]
    public void 表示形式に従って文字にする(string code, double value, string expected)
    {
        var book = new Workbook([], [new CellStyle(code, CellAlignment.General, false)], false, 8, []);
        Assert.AreEqual(expected, new CellFormatter(book).Format(new Cell(0, CellKind.Number, value, null, 0)));
    }

    [TestMethod]
    public void 日付の基準が1904年のファイルを読める()
    {
        using var files = new TestFiles();
        var book = XlsxReader.Read(new XlsxBuilder { WorkbookProperties = "<workbookPr date1904=\"1\"/>", StylesXml = "<cellXfs><xf numFmtId=\"14\"/></cellXfs>" }
            .AddSheet("表", [0]).Save(files));
        Assert.AreEqual("1904/1/1", new CellFormatter(book).Format(book.Sheets[0].GetRow(0).GetCell(0)));
    }

    [TestMethod]
    public void 名前空間が違う厳密な形式も読める()
    {
        using var files = new TestFiles();
        var book = XlsxReader.Read(new XlsxBuilder { SheetNamespace = "http://purl.oclc.org/ooxml/spreadsheetml/main" }.AddSheet("表", ["値"]).Save(files));
        Assert.AreEqual("値", book.Sheets[0].GetRow(0).GetCell(0).Text);
    }

    [TestMethod]
    public void ほかのソフトが開いているファイルを読める()
    {
        using var files = new TestFiles();
        var path = new XlsxBuilder().AddSheet("表", ["値"]).Save(files);
        using var other = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Assert.HasCount(1, XlsxReader.Read(path).Sheets);
    }

    [TestMethod]
    public void 読めないファイルは理由を分けて知らせる()
    {
        using var files = new TestFiles();
        Assert.AreEqual(CompareError.NotFound, GetError(files.GetPath("なし.xlsx")));

        File.WriteAllBytes(files.GetPath("暗号.xlsx"), [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0]);
        Assert.AreEqual(CompareError.EncryptedOrLegacy, GetError(files.GetPath("暗号.xlsx")));

        File.WriteAllText(files.GetPath("文字.xlsx"), "ZIPではない");
        Assert.AreEqual(CompareError.Corrupted, GetError(files.GetPath("文字.xlsx")));

        File.WriteAllBytes(files.GetPath("空.xlsx"), []);
        Assert.AreEqual(CompareError.Corrupted, GetError(files.GetPath("空.xlsx")));

        using (ZipFile.Open(files.GetPath("部品なし.xlsx"), ZipArchiveMode.Create)) { }
        Assert.AreEqual(CompareError.Corrupted, GetError(files.GetPath("部品なし.xlsx")));

        var broken = new XlsxBuilder().AddSheetXml("表", "<sheetData><row r=\"1\"><c r=\"A1\"><v>abc</v></c></row></sheetData>").Save(files, "値.xlsx");
        Assert.AreEqual(CompareError.Corrupted, GetError(broken));

        static CompareError GetError(string path) => Assert.ThrowsExactly<CompareException>(() => XlsxReader.Read(path)).Error;
    }

    [TestMethod]
    public void 一部のシートだけ壊れていても残りを読む()
    {
        using var files = new TestFiles();
        var path = new XlsxBuilder().AddSheet("正常", ["値"]).AddSheetXml("破損", "<sheetData><row r=\"1\"><c r=\"A1\"><v>abc</v></c></row></sheetData>").Save(files);
        var book = XlsxReader.Read(path);
        Assert.AreEqual("正常", book.Sheets.Single().Name);
        Assert.AreEqual(new ReadNote(NoteKind.UnreadableSheet, "破損"), book.Notes.Single());
    }

    [TestMethod]
    public void 画像やグラフのあるシートは注意書きに入れ図形だけのシートは入れない()
    {
        using var files = new TestFiles();
        const string picture = "<xdr:twoCellAnchor><xdr:pic/></xdr:twoCellAnchor>";
        var path = new XlsxBuilder().AddSheet("画像", ["値"]).AddShapes(picture).AddSheet("図形", ["値"]).AddShapes(XlsxBuilder.Shape("四角形 1", "文字", 0, 0, 2, 2)).Save(files);
        Assert.AreEqual(new ReadNote(NoteKind.Drawing, "画像"), XlsxReader.Read(path).Notes.Single());
    }

    [TestMethod]
    public void 壊れた図形があってもセルは読む()
    {
        using var files = new TestFiles();
        var book = XlsxReader.Read(new XlsxBuilder().AddSheet("表", ["値"]).AddShapes("<壊れている").Save(files));
        Assert.AreEqual("値", book.Sheets.Single().GetRow(0).GetCell(0).Text);
        Assert.AreEqual(new ReadNote(NoteKind.Drawing, "表"), book.Notes.Single());
    }

    [TestMethod]
    public void 外部の定義を含むXMLは読まない()
    {
        using var files = new TestFiles();
        var path = new XlsxBuilder().AddSheet("表", ["値"]).Save(files);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.GetEntry("xl/worksheets/sheet1.xml")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open());
            writer.Write("<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/hosts\">]><worksheet><sheetData/></worksheet>");
        }

        Assert.AreEqual(CompareError.Corrupted, Assert.ThrowsExactly<CompareException>(() => XlsxReader.Read(path)).Error);
    }
}

internal static class BuilderExtensions
{
    public static XlsxBuilder With(this XlsxBuilder builder, Action<XlsxBuilder> change)
    {
        change(builder);
        return builder;
    }
}
