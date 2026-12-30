using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class FormatTests
{
    /// <summary>書式の番号。0：なし、1：赤い文字、2：黄色の塗りつぶし、3：四方の罫線、4：右だけの罫線、5：左だけの罫線、6：表示形式、7：斜めの線、8：太字の白い文字と青の塗りつぶし。</summary>
    private const string Styles = """
        <fonts><font><sz val="11"/><name val="游ゴシック"/></font><font><sz val="11"/><color rgb="FFFF0000"/><name val="游ゴシック"/></font><font><b/><sz val="14"/><color theme="0"/><name val="游ゴシック"/></font></fonts>
        <fills><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFFFFF00"/></patternFill></fill><fill><patternFill patternType="solid"><fgColor theme="4"/></patternFill></fill></fills>
        <borders><border/><border><left style="thin"/><right style="thin"/><top style="thin"/><bottom style="thin"/></border><border><right style="thin"/></border><border><left style="thin"/></border><border diagonalUp="1"><diagonal style="medium"><color rgb="FF0000FF"/></diagonal></border></borders>
        <cellXfs><xf/><xf fontId="1"/><xf fillId="2"/><xf borderId="1"/><xf borderId="2"/><xf borderId="3"/><xf numFmtId="14"/><xf borderId="4"/><xf fontId="2" fillId="3"/></cellXfs>
        <dxfs><dxf><font><color rgb="FF00FF00"/></font><fill><patternFill><bgColor rgb="FF00FF00"/></patternFill></fill></dxf></dxfs>
        """;

    private const string Theme = """
        <a:theme xmlns:a="x"><a:themeElements><a:clrScheme name="x"><a:dk1><a:sysClr val="windowText" lastClr="000000"/></a:dk1><a:lt1><a:sysClr val="window" lastClr="FFFFFF"/></a:lt1>
        <a:dk2><a:srgbClr val="0E2841"/></a:dk2><a:lt2><a:srgbClr val="E8E8E8"/></a:lt2><a:accent1><a:srgbClr val="156082"/></a:accent1></a:clrScheme></a:themeElements></a:theme>
        """;

    private static readonly CompareOptions Options = new(ComparesFormats: true);

    private static string Cell(string at, string text = "", int style = 0) => text.Length == 0 ? $"<c r=\"{at}\" s=\"{style}\"/>" : $"<c r=\"{at}\" s=\"{style}\" t=\"str\"><v>{text}</v></c>";

    private static string Rows(params string[] rows) => $"<sheetData>{string.Concat(rows.Select((r, i) => $"<row r=\"{i + 1}\">{r}</row>"))}</sheetData>";

    private static Workbook Read(TestFiles files, string xml, string name, string sharedStrings = "") =>
        XlsxReader.Read(new XlsxBuilder { StylesXml = Styles, ThemeXml = Theme, SharedStringsXml = sharedStrings }.AddSheetXml("表", xml).Save(files, name), WorkbookContents.Formats);

    private static WorkbookComparison Compare(string left, string right, string leftStrings = "", string rightStrings = "")
    {
        using var files = new TestFiles();
        return WorkbookComparer.Compare(Read(files, left, "l.xlsx", leftStrings), Read(files, right, "r.xlsx", rightStrings), Options);
    }

    /// <summary>「行.列:違いの種類」の形で、違うセルを並べる。</summary>
    private static string Describe(WorkbookComparison book) => string.Join(" ", Enumerable.Range(0, book.Sheets[0].Rows.Length)
        .SelectMany(row => book.Sheets[0].FindChanges(row).Select(c => $"{row}.{c.Column}:{c.Kinds}")));

    [TestMethod]
    [DataRow("rgb=\"FF123456\"", 0xFF123456)]
    [DataRow("theme=\"0\"", 0xFFFFFFFF)]
    [DataRow("theme=\"1\"", 0xFF000000)]
    [DataRow("theme=\"4\"", 0xFF156082)]
    [DataRow("theme=\"0\" tint=\"-0.499984740745262\"", 0xFF808080)]
    [DataRow("theme=\"1\" tint=\"0.499984740745262\"", 0xFF7F7F7F)]
    [DataRow("theme=\"4\" tint=\"0.79998168889431442\"", 0xFFC1E5F5)]
    [DataRow("theme=\"4\" tint=\"-0.249977111117893\"", 0xFF104862)]
    [DataRow("indexed=\"10\"", 0xFFFF0000)]
    [DataRow("indexed=\"64\"", 0xFF000000)]
    [DataRow("auto=\"1\"", 0xFF000000)]
    public void 色の指定を画面の色にする(string color, uint expected)
    {
        using var files = new TestFiles();
        var book = XlsxReader.Read(new XlsxBuilder { ThemeXml = Theme, StylesXml = $"<fonts><font><color {color}/></font></fonts><cellXfs><xf/></cellXfs>" }.AddSheet("表", ["a"]).Save(files), WorkbookContents.Formats);
        Assert.AreEqual(expected.ToString("X8"), book.Styles[0].Font.Color.ToString("X8"));
    }

    [TestMethod]
    public void 書式だけの違いは設定したときだけ差分にする()
    {
        var (left, right) = (Rows(Cell("A1", "a") + Cell("B1", "b")), Rows(Cell("A1", "a", 1) + Cell("B1", "c", 2)));
        Assert.AreEqual("0.0:Format 0.1:Value, Format", Describe(Compare(left, right)));

        using var files = new TestFiles();
        var book = WorkbookComparer.Compare(Read(files, left, "l.xlsx"), Read(files, right, "r.xlsx"), CompareOptions.Default);
        Assert.AreEqual("0.1:Value", Describe(book));
        Assert.IsFalse(book.ComparesFormats);
    }

    [TestMethod]
    public void 値のないセルは塗りつぶしと罫線だけを比べ表に含める()
    {
        var left = Rows(Cell("A1", "a"), Cell("A2", style: 0) + Cell("B2", style: 1), Cell("C3", style: 3));
        var right = Rows(Cell("A1", "a"), Cell("A2", style: 2) + Cell("B2", style: 0), Cell("C3", style: 3));
        var book = Compare(left, right);
        Assert.AreEqual("1.0:Format", Describe(book), "値のないセルの文字の色は見えないので、差分にしない");
        Assert.HasCount(3, book.Sheets[0].Rows);
        Assert.HasCount(3, book.Sheets[0].Columns);

        using var files = new TestFiles();
        var plain = XlsxReader.Read(new XlsxBuilder { StylesXml = Styles }.AddSheetXml("表", left).Save(files));
        Assert.AreEqual(1, plain.Sheets[0].RowCount, "書式を比べないときは、値のある範囲だけを読む");
    }

    [TestMethod]
    public void 行と列に付いた書式も効く()
    {
        const string columns = "<cols><col min=\"2\" max=\"2\" width=\"9\" style=\"2\"/></cols>";
        var plain = Rows(Cell("A1", "a"), Cell("A2", "b") + Cell("C2", "c"));
        Assert.AreEqual("0.1:Format 1.1:Format", Describe(Compare(plain, columns + plain)));

        var row = plain.Replace("<row r=\"2\">", "<row r=\"2\" s=\"2\" customFormat=\"1\">");
        Assert.AreEqual("1.1:Format", Describe(Compare(plain, row)));

        var cleared = columns + Rows(Cell("A1", "a") + Cell("B1", style: 0), Cell("A2", "b") + Cell("C2", "c"));
        Assert.AreEqual("0.1:Format", Describe(Compare(cleared, columns + plain)), "列の書式を打ち消したセル");
    }

    [TestMethod]
    public void 罫線は隣のセルに付いていても同じ見た目なら差分にしない()
    {
        // A1の右の線と、B1の左の線は、画面では同じ線になる
        Assert.AreEqual("", Describe(Compare(Rows(Cell("A1", "a", 4) + Cell("B1", "b")), Rows(Cell("A1", "a") + Cell("B1", "b", 5)))));
        Assert.AreEqual("0.0:Format", Describe(Compare(Rows(Cell("A1", "a", 4) + Cell("B1", "b")), Rows(Cell("A1", "a") + Cell("B1", "b")))));
    }

    [TestMethod]
    public void 結合セルの内側の罫線と塗りつぶしは見えないので差分にしない()
    {
        const string merge = "<mergeCells><mergeCell ref=\"A1:C2\"/></mergeCells>";
        var left = Rows(Cell("A1", "a") + Cell("B1", style: 0), Cell("B2", style: 0)) + merge;
        Assert.AreEqual("", Describe(Compare(left, Rows(Cell("A1", "a") + Cell("B1", style: 2), Cell("B2", style: 4)) + merge)));
        Assert.AreEqual("0.1:Format 1.1:Format", Describe(Compare(left, Rows(Cell("A1", "a") + Cell("B1", style: 3), Cell("B2", style: 3)) + merge)), "外側の線は見える");
    }

    [TestMethod]
    public void 続いた行の同じ列の書式の違いは1件にまとめる()
    {
        static string Create(int style, int count) => Rows([.. Enumerable.Range(1, 9).Select(i => Cell($"A{i}", $"行{i}", i <= count ? style : 0) + Cell($"B{i}", "b"))]);
        var sheet = Compare(Create(0, 9), Create(2, 5)).Sheets[0];
        Assert.AreEqual(new Difference(ChangeKind.Modified, 0, 5, 0, 0), sheet.Differences.Single());

        // 途中の行で値も違えば、そこで分ける
        var right = Create(2, 5).Replace("行3", "行3変更");
        CollectionAssert.AreEqual(new[] { (0, 2), (2, 1), (3, 2) }, Compare(Create(0, 9), right).Sheets[0].Differences.Select(d => (d.StartRow, d.RowCount)).ToArray());
    }

    [TestMethod]
    public void 文字の一部の書式の違いを見つけ詳細欄に示す()
    {
        const string plain = "<si><t>期限は月末とする</t></si>";
        const string partial = "<si><r><t>期限は</t></r><r><rPr><strike/><sz val=\"11\"/><color rgb=\"FFFF0000\"/><rFont val=\"游ゴシック\"/></rPr><t>月末</t></r><r><rPr><sz val=\"11\"/><rFont val=\"游ゴシック\"/></rPr><t>とする</t></r></si>";
        const string xml = "<sheetData><row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c></row></sheetData>";
        Assert.AreEqual("", Describe(Compare(xml, xml, partial, partial)));

        var book = Compare(xml, xml, plain, partial);
        Assert.AreEqual("0.0:Format", Describe(book));
        var (left, right) = CellDetail.Create(book, book.Sheets[0], 0, 0, Options);
        Assert.AreEqual("期限は月末とする\n一部の文字の書式：なし", left.Text);
        Assert.AreEqual("期限は月末とする\n一部の文字の書式：「月末」取り消し線・赤（#FF0000）", right.Text);
    }

    [TestMethod]
    public void 詳細欄には違いのある書式だけを名前で並べる()
    {
        var book = Compare(Rows(Cell("A1", "a", 1)), Rows(Cell("A1", "a", 8)));
        var (left, right) = CellDetail.Create(book, book.Sheets[0], 0, 0, Options);
        Assert.AreEqual("a\n文字の大きさ：11ポイント\n太字：なし\n文字の色：赤（#FF0000）\n塗りつぶし：なし", left.Text);
        Assert.AreEqual("a\n文字の大きさ：14ポイント\n太字：あり\n文字の色：白（#FFFFFF）\n塗りつぶし：#156082", right.Text);
        Assert.HasCount(4, right.Ranges);

        book = Compare(Rows("<c r=\"A1\"><v>46021</v></c>"), Rows("<c r=\"A1\" s=\"6\"><v>46021</v></c>"));
        (left, right) = CellDetail.Create(book, book.Sheets[0], 0, 0, Options);
        Assert.AreEqual("46021\n表示形式：標準", left.Text);
        Assert.AreEqual("2025/12/30\n表示形式：yyyy/m/d", right.Text);
    }

    // ---- 描画 ----

    private static (DrawRecorder Left, DrawRecorder Right, GridLayout Layout) Draw(string left, string right)
    {
        var book = Compare(left, right);
        var layout = new GridLayout(book, book.Sheets[0], 1, 1);
        var painter = new GridPainter(book, book.Sheets[0], layout, Options);
        var result = (Left: new DrawRecorder(), Right: new DrawRecorder());
        painter.Draw(result.Left, new TextFitter(c => result.Left.GetAdvance(c)), Side.Left, new Box(0, 0, 600, 300), new GridState(0, 0));
        painter.Draw(result.Right, new TextFitter(c => result.Right.GetAdvance(c)), Side.Right, new Box(0, 0, 600, 300), new GridState(0, 0));
        Assert.AreEqual(0, result.Left.ClipDepth);
        return (result.Left, result.Right, layout);
    }

    [TestMethod]
    public void 書式を比べるときは文字の色と塗りつぶしと罫線を描く()
    {
        var xml = Rows(Cell("A1", "赤", 1) + Cell("B1", "青地", 8), Cell("A2", "b", 2) + Cell("B2", style: 2), Cell("A3", "線", 3) + Cell("B3", style: 7));
        var (left, _, layout) = Draw(xml, xml);
        Assert.AreEqual(0xFFFF0000, left.Texts.Single(t => t.Text == "赤").Color);
        Assert.IsTrue(left.Texts.Single(t => t.Text == "青地") is { IsBold: true, Color: 0xFFFFFFFF });
        Assert.AreEqual(layout.GetColumnLeft(2), left.Fills.Single(f => f.Color == 0xFFFFFF00).Box.Width, 0.001, "同じ色が続くセルはまとめて塗る");
        Assert.HasCount(4, left.Fills.Where(f => f.Color == CellFont.Black), "罫線");
        Assert.AreEqual(0xFF0000FF, left.Slashes.Single());
    }

    [TestMethod]
    public void 書式だけが違うセルは元の色を残して枠で示す()
    {
        var (left, right, _) = Draw(Rows(Cell("A1", "a") + Cell("B1", "b")), Rows(Cell("A1", "a", 2) + Cell("B1", "c", 2)));
        foreach (var side in new[] { left, right })
        {
            var marks = side.Fills.Where(f => f.Color == App.Rendering.Theme.Difference.Strong).ToArray();
            Assert.HasCount(1 + 4, marks, "値の違うセルの塗りつぶしと、書式の違うセルの枠の4辺");
        }

        Assert.HasCount(1, right.Fills.Where(f => f.Color == 0xFFFFFF00), "値も違うセルでは、違いの色を優先する");
    }
}
