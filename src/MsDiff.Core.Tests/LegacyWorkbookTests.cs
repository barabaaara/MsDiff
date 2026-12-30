using System.Text;
using MsDiff.App.Services;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

/// <summary>旧形式（.xls）と、パスワード付きのファイル。</summary>
[TestClass]
public sealed class LegacyWorkbookTests
{
    private static string GetSample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    [TestMethod]
    public void 旧形式の値と表示形式と表の形を読める()
    {
        var book = WorkbookReader.Read(GetSample("旧形式.xls"));
        CollectionAssert.AreEqual(new[] { ("一覧", false), ("非表示", true) }, book.Sheets.Select(s => (s.Name, s.Hidden)).ToArray());

        var sheet = book.Sheets[0];
        var formatter = new CellFormatter(book);
        string Get(int row, int column) => formatter.Format(sheet.GetRow(row).GetCell(column));
        Assert.AreEqual("鈴木", Get(1, 0));
        Assert.AreEqual("2026/12/1", Get(1, 1));
        Assert.AreEqual("1,234.50", Get(1, 2));
        Assert.AreEqual("一行目\n二行目", Get(1, 3));
        Assert.AreEqual("2,469.00", Get(2, 2), "数式は計算結果を読む");
        Assert.AreEqual("TRUE", Get(2, 3));
        Assert.AreEqual("#DIV/0!", Get(3, 2));
        Assert.AreEqual(0.3, sheet.GetRow(3).GetCell(0).Number, "15桁に丸める");

        Assert.AreEqual(new MergeRange(5, 0, 6, 2), sheet.Merges.Single());
        Assert.AreEqual((7, 4), (sheet.RowCount, sheet.ColumnCount));
        Assert.IsTrue(sheet.GetRow(2).Hidden);
        Assert.AreEqual(CellAlignment.Center, book.GetStyle(sheet.GetRow(0).GetCell(0).Style).Alignment);
    }

    [TestMethod]
    public void 旧形式と新しい形式は値だけを比べる()
    {
        using var files = new TestFiles();
        var xlsx = XlsxReader.Read(new XlsxBuilder { StylesXml = "<cellXfs><xf/><xf numFmtId=\"14\"/></cellXfs>" }.AddSheetXml("一覧", $"""
            <sheetData><row r="1"><c r="A1" t="str"><v>名前</v></c><c r="B1" t="str"><v>日付</v></c><c r="C1" t="str"><v>金額</v></c><c r="D1" t="str"><v>備考</v></c></row>
            <row r="2"><c r="A2" t="str"><v>鈴木</v></c><c r="B2" s="1"><v>{new DateTime(2026, 12, 1).ToOADate()}</v></c><c r="C2"><v>1234.5</v></c><c r="D2" t="str"><v>一行目&#10;二行目</v></c></row>
            <row r="3"><c r="A3" t="str"><v>佐藤</v></c><c r="B3" s="1"><v>{new DateTime(2027, 1, 15).ToOADate()}</v></c><c r="C3"><f>C2*2</f><v>2469</v></c><c r="D3" t="b"><v>1</v></c></row>
            <row r="4"><c r="A4"><v>0.30000000000000004</v></c><c r="C4" t="e"><f>1/0</f><v>#DIV/0!</v></c></row><row r="6"><c r="A6" t="str"><v>結合</v></c></row></sheetData><mergeCells><mergeCell ref="A6:C7"/></mergeCells>
            """).AddShapes(XlsxBuilder.Shape("四角形 1", "新しい形式だけの図形", 0, 0, 2, 2)).Save(files));
        var book = WorkbookComparer.Compare(WorkbookReader.Read(GetSample("旧形式.xls")), xlsx, new CompareOptions(ComparesFormats: true));

        Assert.AreEqual(ChangeKind.Same, book.Sheets[0].Kind);
        Assert.IsEmpty(book.Sheets[0].Shapes);
        Assert.IsFalse(book.ComparesFormats);
        Assert.AreEqual("2,469.00", App.Rendering.CellDetail.Create(book, book.Sheets[0], 2, 2, CompareOptions.Default).Left.Text, "旧形式では読めない数式は、詳細欄にも出さない");
        Assert.AreEqual("2469", App.Rendering.CellDetail.Create(book, book.Sheets[0], 2, 2, CompareOptions.Default).Right.Text);
        Assert.AreEqual("旧形式（.xls）などのファイル（値だけを比べ、数式・書式・図形は比べていません）：左", NoteMessages.Create(book).Single());
    }

    [TestMethod]
    public void 文字がシフトJISで書かれた古いファイルも読める()
    {
        // Excel 4.0の形式。シートの始まり、文字1つ、終わりの3つの記録だけからなる
        using var files = new TestFiles();
        var path = files.GetPath("古い形式.xls");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = Encoding.GetEncoding(932).GetBytes("購買一覧");
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            Write(writer, 0x0409, 0x00, 0x04, 0x10, 0x00, 0x00, 0x00);
            Write(writer, 0x0200, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0);
            Write(writer, 0x0204, [0, 0, 0, 0, 0, 0, (byte)text.Length, 0, .. text]);
            Write(writer, 0x000A);
        }

        Assert.AreEqual("購買一覧", WorkbookReader.Read(path).Sheets.Single().GetRow(0).GetCell(0).Text);

        static void Write(BinaryWriter writer, ushort id, params byte[] data)
        {
            writer.Write(id);
            writer.Write((ushort)data.Length);
            writer.Write(data);
        }
    }

    [TestMethod]
    [DataRow("旧形式_パスワード付き.xls")]
    [DataRow("パスワード付き.xlsx")]
    public void パスワード付きのファイルは理由を示す(string name) =>
        Assert.AreEqual(CompareError.Encrypted, Assert.ThrowsExactly<CompareException>(() => WorkbookReader.Read(GetSample(name))).Error);

    [TestMethod]
    public void 壊れたファイルは拡張子によらず読めないことを示す()
    {
        using var files = new TestFiles();
        var bytes = File.ReadAllBytes(GetSample("旧形式.xls"));
        foreach (var length in new[] { 0, 1, 8, 600, bytes.Length / 2 }) Check($"途中まで{length}.xls", bytes[..length]);
        Check("文字.xls", "<html>表</html>"u8.ToArray());
        Check("ZIP.xlsx", [(byte)'P', (byte)'K', 3, 4]);

        // 途中のデータが壊れていても、決まった種類の例外だけになる
        var random = new Random(5);
        for (var i = 0; i < 200; i++)
        {
            var broken = (byte[])bytes.Clone();
            for (var j = 0; j < 20; j++) broken[random.Next(8, broken.Length)] = (byte)random.Next(256);
            var path = files.GetPath("壊れている.xls");
            File.WriteAllBytes(path, broken);
            try
            {
                WorkbookReader.Read(path);
            }
            catch (CompareException)
            {
            }
        }

        void Check(string name, byte[] content)
        {
            File.WriteAllBytes(files.GetPath(name), content);
            Assert.AreEqual(CompareError.Corrupted, Assert.ThrowsExactly<CompareException>(() => WorkbookReader.Read(files.GetPath(name))).Error, name);
        }
    }
}
