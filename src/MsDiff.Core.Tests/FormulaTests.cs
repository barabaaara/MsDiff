using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class FormulaTests
{
    /// <summary>1行に、値か「=」で始まる数式を並べる。数式の計算結果は、数式の文字数とする。</summary>
    private static string Row(int number, params object?[] cells) => $"<row r=\"{number}\">{string.Concat(cells.Select((cell, i) => cell switch
    {
        null => "",
        string s when s.StartsWith('=') => $"<c r=\"{ColumnName.Get(i)}{number}\"><f>{s[1..].Replace("<", "&lt;")}</f><v>{s.Length}</v></c>",
        string s => $"<c r=\"{ColumnName.Get(i)}{number}\" t=\"str\"><v>{s}</v></c>",
        _ => $"<c r=\"{ColumnName.Get(i)}{number}\"><v>{cell}</v></c>",
    }))}</row>";

    private static string Table(params object?[][] rows) => $"<sheetData>{string.Concat(rows.Select((r, i) => Row(i + 1, r)))}</sheetData>";

    private static WorkbookComparison Compare(XlsxBuilder left, XlsxBuilder right, CompareOptions? options = null)
    {
        using var files = new TestFiles();
        return WorkbookComparer.Compare(XlsxReader.Read(left.Save(files, "l.xlsx")), XlsxReader.Read(right.Save(files, "r.xlsx")), options ?? CompareOptions.Default);
    }

    private static SheetComparison Compare(object?[][] left, object?[][] right, CompareOptions? options = null) =>
        Compare(new XlsxBuilder().AddSheetXml("表", Table(left)), new XlsxBuilder().AddSheetXml("表", Table(right)), options).Sheets[0];

    /// <summary>「行.列:違いの種類」の形で、違うセルを並べる。</summary>
    private static string Describe(SheetComparison sheet) => string.Join(" ", Enumerable.Range(0, sheet.Rows.Length)
        .SelectMany(row => sheet.FindChanges(row).Select(c => $"{row}.{c.Column}:{c.Kinds}").Prepend(sheet.Rows[row].Kind is ChangeKind.Added or ChangeKind.Deleted ? $"{row}:{sheet.Rows[row].Kind}" : ""))
        .Where(s => s.Length > 0));

    [TestMethod]
    [DataRow("B2*2", "C4*2")]
    [DataRow("$B2+B$2+$B$2", "$B4+C$2+$B$2")]
    [DataRow("SUM(A1:B10)/LOG10(A1)", "SUM(B3:C12)/LOG10(B3)")]
    [DataRow("SUM(A:C)+SUM(1:$3)", "SUM(B:D)+SUM(3:$3)")]
    [DataRow("'A1 の表'!A1&\"A1\"\"B2\"", "'A1 の表'!B3&\"A1\"\"B2\"")]
    [DataRow("集計!A1+表1[A1]+A1.5+_A1", "集計!B3+表1[A1]+A1.5+_A1")]
    [DataRow("IF(A1=\"\",#N/A,A1#)", "IF(B3=\"\",#N/A,B3#)")]
    [DataRow("XFD1+AZ9", "#REF!+BA11")]
    public void 数式の番地だけをずらす(string source, string expected) => Assert.AreEqual(expected, FormulaScanner.Shift(source, 2, 1));

    [TestMethod]
    public void 続いたセルで共有している数式と配列数式を読める()
    {
        using var files = new TestFiles();
        var sheet = XlsxReader.Read(new XlsxBuilder().AddSheetXml("表", """
            <sheetData>
            <row r="1"><c r="B1"><f t="shared" ref="B1:B3" si="0">_xlfn.XLOOKUP(A1,$D$1:$D$9,E1)</f><v>1</v></c><c r="C1"><f t="array" ref="C1:C2">A1:A2*2</f><v>2</v></c></row>
            <row r="2"><c r="B2"><f t="shared" si="0"/><v>1</v></c><c r="C2"><v>4</v></c></row>
            <row r="3"><c r="A3"><v>1</v></c><c r="B3" t="str"><f t="shared" si="0"/><v></v></c></row>
            </sheetData>
            """).Save(files)).Sheets[0];

        Assert.AreEqual("=XLOOKUP(A1,$D$1:$D$9,E1)", sheet.GetRow(0).GetFormula(1)!.Value.Text);
        Assert.AreEqual("=XLOOKUP(A2,$D$1:$D$9,E2)", sheet.GetRow(1).GetFormula(1)!.Value.Text);
        Assert.AreEqual("=XLOOKUP(A3,$D$1:$D$9,E3)", sheet.GetRow(2).GetFormula(1)?.Text, "結果が空の数式も残す");
        Assert.AreEqual("{=A1:A2*2}", sheet.GetRow(0).GetFormula(2)!.Value.Text);
        Assert.IsNull(sheet.GetRow(1).GetFormula(2));
    }

    [TestMethod]
    public void 結果が同じでも数式が違えば差分にする()
    {
        var left = new object?[][] { [1, 2, "=A1+B1"], [1, 2, "=A2*B2"], [1, 2, "=A3-B3"] };
        var right = new object?[][] { [1, 2, "=A1+B1"], [1, 2, "=A2/B2"], [1, 2, 6] };
        Assert.AreEqual("1.2:Formula 2.2:Formula", Describe(Compare(left, right)), "数式を値に置き換えたものも含む");
        Assert.IsEmpty(Compare(left, right, new CompareOptions(ComparesFormulas: false)).Differences);
    }

    [TestMethod]
    public void 行の挿入で番地がずれただけの数式は差分にしない()
    {
        // 右は、2行目に1行挿入したもの。番地は、Excelが自動で書き換えた後の内容
        var left = new object?[][] { ["率", 3], ["a", 1, "=B2*$B$1"], ["b", 2, "=B3*$B$1"], ["c", 3, "=C3+B4"], ["計", "=SUM(B2:B4)", "=SUM($C$2:$C$4)"] };
        var right = new object?[][] { ["率", 3], ["x", 9, "=B2*$B$1"], ["a", 1, "=B3*$B$1"], ["b", 2, "=B4*$B$1"], ["c", 3, "=C4+B5"], ["計", "=SUM(B3:B5)", "=SUM($C$3:$C$5)"] };
        Assert.AreEqual("1:Added", Describe(Compare(left, right)));

        // 挿入した行も合計に入れた場合は、範囲が広がったので差分になる
        right[^1] = ["計", "=SUM(B2:B5)", "=SUM($C$3:$C$5)"];
        Assert.AreEqual("1:Added 5.1:Formula", Describe(Compare(left, right)));
    }

    [TestMethod]
    public void 行の削除で縮んだ範囲は差分にせず消えたセルを指す数式は差分にする()
    {
        var left = new object?[][] { ["a", 1], ["b", 2], ["c", 3], ["計", "=SUM(B1:B3)", "=B3*2"] };
        var right = new object?[][] { ["a", 1], ["b", 2], ["計", "=SUM(B1:B2)", "=#REF!*2"] };
        Assert.AreEqual("2:Deleted 3.2:Value, Formula", Describe(Compare(left, right)));
    }

    [TestMethod]
    public void 列の挿入とほかのシートの行の挿入でも番地のずれを見分ける()
    {
        XlsxBuilder Create(string formula, string total, params object?[][] data) =>
            new XlsxBuilder().AddSheetXml("計算", Table([["名前", formula], ["合計", total]])).AddSheetXml("元 データ", Table(data));

        object?[] a = ["a", "あ", 1], b = ["b", "い", 2], c = ["c", "う", 3];
        var left = Create("='元 データ'!C2", "=SUM('元 データ'!C1:C3)", a, b, c);
        var right = Create("='元 データ'!C3", "=SUM('元 データ'!C1:C4)", a, ["x", "え", 9], b, c);
        Assert.AreEqual("", Describe(Compare(left, right).Sheets[0]));

        // 1つ上のセルを指すように変えると、差分になる
        Assert.AreEqual("0.1:Formula", Describe(Compare(left, Create("='元 データ'!C1", "=SUM('元 データ'!C1:C4)", a, ["x", "え", 9], b, c)).Sheets[0]));

        // 数式のあるシートに列を挿入した場合
        var wide = new XlsxBuilder().AddSheetXml("計算", Table([[null, "名前", "='元 データ'!C2"], ["追加", "合計", "=SUM('元 データ'!C1:C3)"], [null, "差", "=C1-C2"], [null, "比", "=C1/C2"]])).AddSheetXml("元 データ", Table([a, b, c]));
        var narrow = new XlsxBuilder().AddSheetXml("計算", Table([["名前", "='元 データ'!C2"], ["合計", "=SUM('元 データ'!C1:C3)"], ["差", "=B1-B2"], ["比", "=B1/B2"]])).AddSheetXml("元 データ", Table([a, b, c]));
        Assert.AreEqual("", Describe(Compare(narrow, wide).Sheets[0]), "列の追加だけになる");
    }

    [TestMethod]
    public void 計算結果のない数式も番地のずれだけなら差分にしない()
    {
        static string Uncalculated(int count) => $"<sheetData>{string.Concat(Enumerable.Range(1, count).Select(i => $"<row r=\"{i}\"><c r=\"A{i}\" t=\"str\"><v>品目{(count == 6 && i > 2 ? i - 1 : i)}{(count == 6 && i == 2 ? "追加" : "")}</v></c><c r=\"B{i}\"><f>LEN(A{i})*2</f></c></row>"))}</sheetData>";
        var sheet = Compare(new XlsxBuilder().AddSheetXml("表", Uncalculated(5)), new XlsxBuilder().AddSheetXml("表", Uncalculated(6))).Sheets[0];
        Assert.HasCount(1, sheet.Differences);
        Assert.AreEqual(ChangeKind.Added, sheet.Differences[0].Kind);
    }

    [TestMethod]
    public void 合計の行は数式が同じなら値が変わっても1つの変更にする()
    {
        // 数式の計算結果は、差し替えて別の値にする
        static XlsxBuilder Create(int price, int total) => new XlsxBuilder().AddSheetXml("表",
            Table(["a", 10], ["b", price], ["計", "=SUM(B1:B2)", "=B3*2"]).Replace("<v>11</v>", $"<v>{total}</v>").Replace("<v>5</v>", $"<v>{total * 2}</v>"));
        Assert.AreEqual("1.1:Value 2.1:Value 2.2:Value", Describe(Compare(Create(20, 30), Create(25, 35)).Sheets[0]));
    }

    [TestMethod]
    public void 詳細欄には数式も出し違う部分だけを示す()
    {
        var book = Compare(new XlsxBuilder().AddSheetXml("表", Table([1, "=A1+10", "=A1"])), new XlsxBuilder().AddSheetXml("表", Table([1, "=A1+20", 3])));
        var (left, right) = App.Rendering.CellDetail.Create(book, book.Sheets[0], 0, 1, CompareOptions.Default);
        Assert.AreEqual("6\n数式：=A1+10", left.Text);
        Assert.AreEqual("10", left.Text.Substring(left.Ranges.Single().Start, left.Ranges.Single().Length));
        Assert.AreEqual("20", right.Text.Substring(right.Ranges.Single().Start, right.Ranges.Single().Length));
        Assert.AreEqual("3\n数式：なし", App.Rendering.CellDetail.Create(book, book.Sheets[0], 0, 2, CompareOptions.Default).Right.Text);
    }
}
