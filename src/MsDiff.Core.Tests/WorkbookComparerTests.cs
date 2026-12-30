using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class WorkbookComparerTests
{
    private static readonly object?[] Header = ["番号", "名前", "数量", "備考"];

    private static object?[] Row(int number, string? note = null) => [number, $"品目{number}", number * 10 + 3, note ?? $"備考{number}"];

    private static object?[][] Table(int count) => [Header, .. Enumerable.Range(1, count).Select(i => Row(i))];

    private static SheetComparison Compare(object?[][] left, object?[][] right, CompareOptions? options = null)
    {
        using var files = new TestFiles();
        return WorkbookComparer.Compare(
            XlsxReader.Read(new XlsxBuilder().AddSheet("表", left).Save(files, "left.xlsx")),
            XlsxReader.Read(new XlsxBuilder().AddSheet("表", right).Save(files, "right.xlsx")),
            options ?? CompareOptions.Default).Sheets.Single();
    }

    private static string Describe(SheetComparison result) =>
        string.Join(" ", result.Differences.Select(d => $"{d.Kind}{(d.IsColumn ? "列" : "")}:{(d.IsColumn ? d.StartColumn : d.StartRow)}+{(d.IsColumn ? d.ColumnCount : d.RowCount)}"));

    [TestMethod]
    public void 同じ内容なら差分なし()
    {
        var result = Compare(Table(20), Table(20));
        Assert.IsEmpty(result.Differences);
        Assert.AreEqual(ChangeKind.Same, result.Kind);
    }

    [TestMethod]
    public void セルの変更を見つける()
    {
        var right = Table(20);
        right[5] = [5, "品目5", 999, "備考5"];
        var result = Compare(Table(20), right);
        Assert.AreEqual("Modified:5+1", Describe(result));
        Assert.AreEqual(2, result.Differences[0].StartColumn);
        CollectionAssert.AreEqual(new[] { false, false, true, false }, result.ChangedColumns);
    }

    [TestMethod]
    public void 値が空になったセルと新しく入ったセルも変更にする()
    {
        object?[][] left = [Header, Row(1), [2, "品目2", null, "備考2"]];
        object?[][] right = [Header, [1, "品目1", null, "備考1"], Row(2)];
        Assert.AreEqual("Modified:1+1 Modified:2+1", Describe(Compare(left, right)));
    }

    [TestMethod]
    public void 続いた行の追加と削除はまとめて1件にする()
    {
        var left = Table(20).ToList();
        var right = Table(20).ToList();
        right.InsertRange(6, [Row(101), Row(102)]);
        right.RemoveRange(15, 3);
        Assert.AreEqual("Added:6+2 Deleted:15+3", Describe(Compare([.. left], [.. right])));
    }

    [TestMethod]
    public void 追加した行の隣が変更されていても取り違えない()
    {
        var right = Table(20).ToList();
        right[8] = Row(8, "変更した備考");
        right.Insert(8, Row(500));
        Assert.AreEqual("Added:8+1 Modified:9+1", Describe(Compare(Table(20), [.. right])));
    }

    [TestMethod]
    public void 先頭と末尾の変更を見つける()
    {
        var right = Table(10);
        right[0] = ["番号", "名称", "数量", "備考"];
        right[10] = Row(10, "変更");
        Assert.AreEqual("Modified:0+1 Modified:10+1", Describe(Compare(Table(10), right)));
    }

    [TestMethod]
    public void 片方が空のシートでも比べられる()
    {
        Assert.AreEqual("Added:0+11", Describe(Compare([], Table(10))).Replace("Added列:0+4 ", ""));
        Assert.IsEmpty(Compare([], []).Differences);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    public void 列の追加を見つけ行は揃ったままにする(int position)
    {
        var right = Table(30).Select((row, i) => (object?[])[.. row[..position], i == 0 ? "追加列" : $"値{i * 7}", .. row[position..]]).ToArray();
        var result = Compare(Table(30), right);
        Assert.AreEqual($"Added列:{position}+1", Describe(result));
        Assert.IsTrue(result.Rows.All(r => r.Kind == ChangeKind.Same));
    }

    [TestMethod]
    public void 列の削除を見つける()
    {
        var right = Table(30).Select(row => (object?[])[row[0], .. row[2..]]).ToArray();
        Assert.AreEqual("Deleted列:1+1", Describe(Compare(Table(30), right)));
    }

    [TestMethod]
    public void 列の値がすべて変わっても行の追加を見つける()
    {
        var right = Table(400).Select((row, i) => i == 0 ? row : (object?[])[row[0], row[1], row[2], "更新" + (i * 13)]).ToList();
        right.Insert(100, [9999, "追加した品目", 1, "追加"]);
        var result = Compare(Table(400), [.. right]);
        Assert.AreEqual(1, result.Differences.Count(d => d.Kind == ChangeKind.Added));
        Assert.AreEqual(400, result.Differences.Count(d => d.Kind == ChangeKind.Modified));
        Assert.AreEqual(100, result.Differences.Single(d => d.Kind == ChangeKind.Added).StartRow);
    }

    [TestMethod]
    public void 大きな表の2列がすべて変わっても番号の列で行を揃える()
    {
        var right = Table(3000).Select((row, i) => i == 0 ? row : (object?[])[row[0], row[1], i * 1000 + 7, "更新" + (i * 13)]).ToList();
        right.Insert(100, [9999, "追加した品目", 1, "追加"]);
        var result = Compare(Table(3000), [.. right]);
        Assert.AreEqual(1, result.Differences.Count(d => d.Kind == ChangeKind.Added));
        Assert.AreEqual(3000, result.Differences.Count(d => d.Kind == ChangeKind.Modified));
    }

    [TestMethod]
    public void 行の中身を消したときは1つの変更にする()
    {
        object?[][] left = [["見出し"], ["消える説明"], ["残る説明"]];
        object?[][] right = [["見出し"], [], ["残る説明"]];
        Assert.AreEqual("Modified:1+1", Describe(Compare(left, right)));
        Assert.AreEqual("Modified:1+1", Describe(Compare(right, left)));
    }

    [TestMethod]
    public void 値が1つだけの行を書き換えたときは1つの変更にする()
    {
        object?[][] left = [["見出し"], [100], ["残る説明"]];
        object?[][] right = [["見出し"], [250], ["残る説明"]];
        Assert.AreEqual("Modified:1+1", Describe(Compare(left, right)));
    }

    [TestMethod]
    public void 数値の1と文字列の1は差分にする() => Assert.AreEqual("Modified:1+1", Describe(Compare([Header, [1, "a", 1, "b"]], [Header, [1, "a", "1", "b"]])));

    [TestMethod]
    public void 有効数字15桁より細かい違いは無視する()
    {
        using var files = new TestFiles();
        Workbook Read(string value, string name) => XlsxReader.Read(new XlsxBuilder().AddSheetXml("表", $"<sheetData><row r=\"1\"><c r=\"A1\"><v>{value}</v></c></row></sheetData>").Save(files, name));
        var left = Read("0.14285714285714285", "a.xlsx");
        Assert.AreEqual(0, WorkbookComparer.Compare(left, Read("0.142857142857143", "b.xlsx"), CompareOptions.Default).DifferenceCount);
        Assert.AreEqual(1, WorkbookComparer.Compare(left, Read("0.14285714285715", "c.xlsx"), CompareOptions.Default).DifferenceCount);
    }

    [TestMethod]
    [DataRow("ＡＢＣ 1", "ABC 1", false, false, true)]
    [DataRow("abc", "ABC", false, true, false)]
    [DataRow("一行目\n二行目", "一行目 二行目", true, false, false)]
    public void 設定した違いを無視する(string left, string right, bool whitespace, bool ignoreCase, bool width)
    {
        object?[][] Sheet(string text) => [Header, [1, text, 2, "同じ"]];
        Assert.HasCount(1, Compare(Sheet(left), Sheet(right)).Differences);
        Assert.IsEmpty(Compare(Sheet(left), Sheet(right), new CompareOptions(whitespace, ignoreCase, width)).Differences);
    }

    [TestMethod]
    public void シートは名前で対応させ片側だけのシートも並べる()
    {
        using var files = new TestFiles();
        var left = new XlsxBuilder().AddSheet("概要", ["a"]).AddSheet("旧", ["b"], ["c"]).AddSheet("一覧", ["c"]).Save(files, "l.xlsx");
        var right = new XlsxBuilder().AddSheet("概要", ["a"]).AddSheet("一覧", ["d"]).AddSheet("新", ["e"]).Save(files, "r.xlsx");
        var result = WorkbookComparer.Compare(XlsxReader.Read(left), XlsxReader.Read(right), CompareOptions.Default);

        Assert.AreEqual("概要:Same 旧:Deleted 一覧:Modified 新:Added", string.Join(" ", result.Sheets.Select(s => $"{s.Name}:{s.Kind}")));
        Assert.AreEqual("Deleted:0+2", Describe(result.Sheets[1]));
    }

    [TestMethod]
    public void 名前の違うシートを指定して組にできる()
    {
        using var files = new TestFiles();
        var left = XlsxReader.Read(new XlsxBuilder().AddSheet("概要", ["a"]).AddSheet("10月", ["b"]).Save(files, "l.xlsx"));
        var right = XlsxReader.Read(new XlsxBuilder().AddSheet("概要", ["a"]).AddSheet("11月", ["b"]).Save(files, "r.xlsx"));
        string Names(params SheetPair[] pairs) =>
            string.Join(" ", WorkbookComparer.Compare(left, right, CompareOptions.Default, pairs).Sheets.Select(s => $"{s.Name}:{s.Kind}"));

        Assert.AreEqual("概要:Same 10月:Deleted 11月:Added", Names());
        Assert.AreEqual("概要:Same 10月 ⇔ 11月:Same", Names(new SheetPair("10月", "11月")));
        Assert.AreEqual("10月 ⇔ 概要:Modified 概要 ⇔ 11月:Modified", Names(new SheetPair("10月", "概要"), new SheetPair("概要", "11月")));
        Assert.AreEqual("概要:Same 10月:Deleted 11月:Added", Names(new SheetPair("ない名前", "11月")));
    }

    [TestMethod]
    public void 揃えた並びには左右のすべての行が順番どおりに1回ずつ出てくる()
    {
        var random = new Random(3);
        for (var n = 0; n < 60; n++)
        {
            var left = Table(random.Next(0, 40)).ToList();
            var right = left.ToList();
            for (var i = 0; i < 6; i++)
            {
                if (right.Count > 1 && random.Next(3) == 0) right.RemoveAt(random.Next(right.Count));
                if (random.Next(3) == 0) right.Insert(random.Next(right.Count + 1), Row(random.Next(1000, 2000)));
                if (right.Count > 0 && random.Next(2) == 0) right[random.Next(right.Count)] = Row(random.Next(1, 40), "変更" + i);
            }

            var result = Compare([.. left], [.. right]);
            CollectionAssert.AreEqual(Enumerable.Range(0, left.Count).ToArray(), result.Rows.Where(r => r.Left >= 0).Select(r => r.Left).ToArray());
            CollectionAssert.AreEqual(Enumerable.Range(0, right.Count).ToArray(), result.Rows.Where(r => r.Right >= 0).Select(r => r.Right).ToArray());
        }
    }

    [TestMethod]
    public async Task 種類の違いと対応していない種類を知らせる()
    {
        async Task<CompareError> GetError(string left, string right) =>
            (await Assert.ThrowsExactlyAsync<CompareException>(() => FileComparer.CompareAsync(left, right, CompareOptions.Default))).Error;

        Assert.AreEqual(CompareError.UnsupportedExtension, await GetError("a.xlsx", "b.csv"));
        Assert.AreEqual(CompareError.KindMismatch, await GetError("a.xlsx", "b.docx"));
        Assert.AreEqual(CompareError.NotFound, await GetError("a.pptx", "b.pptx"));
    }

    [TestMethod]
    public void 同じくらい似た短い行が続いても1行ずつの変更として数える()
    {
        using var files = new TestFiles();
        var left = XlsxReader.Read(new XlsxBuilder().AddSheet("表", ["Abc"], ["a b"], ["ＡＢ"]).Save(files, "l.xlsx"));
        var right = XlsxReader.Read(new XlsxBuilder().AddSheet("表", ["abc"], ["ab"], ["AB"]).Save(files, "r.xlsx"));
        var sheet = WorkbookComparer.Compare(left, right, new CompareOptions(IgnoreCase: true)).Sheets[0];
        CollectionAssert.AreEqual(new[] { ChangeKind.Modified, ChangeKind.Modified }, sheet.Differences.Select(d => d.Kind).ToArray());
    }

    [TestMethod]
    public void 番号付きの表に行を足すと番号ではなく内容の合う行同士を組にする()
    {
        using var files = new TestFiles();
        var left = XlsxReader.Read(new XlsxBuilder().AddSheet("表", ["No", "項目", "必須"], [2, "取込元", "○"], [3, "備考", "－"]).Save(files, "l.xlsx"));
        var right = XlsxReader.Read(new XlsxBuilder().AddSheet("表", ["No", "項目", "必須"], [2, "取込元", "○"], [3, "再実行の区分", "－"], [4, "備考", "－"]).Save(files, "r.xlsx"));
        var sheet = WorkbookComparer.Compare(left, right, CompareOptions.Default).Sheets[0];
        CollectionAssert.AreEqual(new[] { ChangeKind.Same, ChangeKind.Same, ChangeKind.Added, ChangeKind.Modified }, sheet.Rows.Select(r => r.Kind).ToArray());
    }
}
