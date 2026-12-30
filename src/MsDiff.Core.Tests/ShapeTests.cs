using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class ShapeTests
{
    private static readonly object?[][] Values = [["a", 1], ["b", 2], ["c", 3]];

    private static WorkbookComparison Compare(string[] left, string[] right, object?[][]? rightValues = null, CompareOptions? options = null)
    {
        using var files = new TestFiles();
        return WorkbookComparer.Compare(XlsxReader.Read(new XlsxBuilder().AddSheet("表", Values).AddShapes(left).Save(files, "l.xlsx")),
            XlsxReader.Read(new XlsxBuilder().AddSheet("表", rightValues ?? Values).AddShapes(right).Save(files, "r.xlsx")), options ?? CompareOptions.Default);
    }

    [TestMethod]
    public void 図形の文字と位置を読みグループの中も読む()
    {
        using var files = new TestFiles();
        const string group = "<xdr:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"200\" cy=\"100\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"200\" cy=\"100\"/></a:xfrm></xdr:grpSpPr>";
        const string transform = "<a:xfrm><a:off x=\"100\" y=\"50\"/><a:ext cx=\"100\" cy=\"50\"/></a:xfrm>";
        var shapes = XlsxReader.Read(new XlsxBuilder().AddSheet("表", Values).AddShapes(
            XlsxBuilder.Shape("四角形 1", "一行目\n二行目", 2, 1, 4, 3, isFilled: false),
            $"<xdr:twoCellAnchor>{XlsxBuilder.Marker("from", 10, 0)}{XlsxBuilder.Marker("to", 14, 4)}<xdr:grpSp>{group}{XlsxBuilder.ShapeBody("四角形 2", "グループの中", transform: transform)}</xdr:grpSp></xdr:twoCellAnchor>",
            XlsxBuilder.Shape("空 3", " ", 0, 0, 1, 1),
            XlsxBuilder.Shape("隠れた図形", "見えない", 0, 0, 1, 1).Replace("<xdr:cNvPr ", "<xdr:cNvPr hidden=\"1\" "),
            $"<xdr:oneCellAnchor>{XlsxBuilder.Marker("from", 1, 1)}<xdr:ext cx=\"952500\" cy=\"190500\"/>{XlsxBuilder.ShapeBody("テキスト 4", "大きさで指定")}</xdr:oneCellAnchor>").Save(files)).Sheets[0].Shapes;

        Assert.HasCount(3, shapes);
        Assert.AreEqual("一行目\n二行目", shapes[0].Text);
        Assert.IsFalse(shapes[0].IsFilled);
        Assert.AreEqual(VerticalPosition.Center, shapes[0].VerticalPosition);
        Assert.AreEqual((2, 1, 4, 3), (shapes[0].TopLeft.Row, shapes[0].TopLeft.Column, shapes[0].BottomRight.Row, shapes[0].BottomRight.Column));
        Assert.AreEqual((12, 2), (shapes[1].TopLeft.Row, shapes[1].TopLeft.Column), "グループの右下の4分の1");
        Assert.AreEqual((2, 2, 36.0), (shapes[2].BottomRight.Row, shapes[2].BottomRight.Column, shapes[2].BottomRight.X), "1行の高さは20、1列の幅は64ピクセル");
    }

    [TestMethod]
    public void 図形の変更と追加と削除を上から順に数える()
    {
        var sheet = Compare(
            [XlsxBuilder.Shape("四角形 1", "処理を始める", 5, 0, 7, 2), XlsxBuilder.Shape("四角形 2", "同じ", 9, 0, 11, 2), XlsxBuilder.Shape("四角形 3", "消える図形", 13, 0, 15, 2)],
            [XlsxBuilder.Shape("四角形 2", "同じ", 9, 3, 11, 5), XlsxBuilder.Shape("四角形 1", "処理を終える", 5, 0, 7, 2), XlsxBuilder.Shape("四角形 9", "別の内容", 1, 1, 3, 3)],
            [["a", 1], ["b", 9], ["c", 3]]).Sheets[0];

        CollectionAssert.AreEqual(new[] { (ChangeKind.Modified, 1, false), (ChangeKind.Added, 1, true), (ChangeKind.Modified, 5, true), (ChangeKind.Deleted, 13, true) },
            sheet.Differences.Select(d => (d.Kind, d.StartRow, d.IsShape)).ToArray(), "位置と重なりの順番だけの違いは差分にしない");
        var (left, right) = CellDetail.Create(sheet, sheet.Differences[2].Shape, CompareOptions.Default);
        Assert.AreEqual("左 A6 の図形［四角形 1］", left.Title);
        Assert.AreEqual("終え", right.Text.Substring(right.Ranges.Single().Start, right.Ranges.Single().Length));
        Assert.AreEqual("右　対応する図形なし", CellDetail.Create(sheet, sheet.Differences[3].Shape, CompareOptions.Default).Right.Title);
    }

    [TestMethod]
    public void 図形が値の範囲の外にあっても行や列の差分にはしない()
    {
        var left = new[] { XlsxBuilder.Shape("四角形 1", "文字", 20, 5, 22, 8) };
        var right = new[] { XlsxBuilder.Shape("四角形 1", "文字", 30, 7, 32, 9) };
        var sheet = Compare(left, right).Sheets[0];
        Assert.IsEmpty(sheet.Differences);
        Assert.HasCount(33, sheet.Rows);
        Assert.HasCount(10, sheet.Columns);

        // 行を足しても、差分はその1件だけ
        sheet = Compare(left, right, [["a", 1], ["b", 2], ["追加", 9], ["c", 3]]).Sheets[0];
        Assert.AreEqual(new Difference(ChangeKind.Added, 2, 1, 0, 0), sheet.Differences.Single());
        Assert.HasCount(3, Compare(left, right, options: new CompareOptions(ComparesShapes: false)).Sheets[0].Rows);
    }

    [TestMethod]
    public void 図形だけのシートも表示できる()
    {
        using var files = new TestFiles();
        Workbook Read(string name, string text) => XlsxReader.Read(new XlsxBuilder().AddSheet("図").AddShapes(XlsxBuilder.Shape("四角形 1", text, 1, 1, 3, 3)).AddSheet(name).AddShapes(XlsxBuilder.Shape("四角形 1", text, 1, 1, 3, 3)).Save(files, name + ".xlsx"));
        var book = WorkbookComparer.Compare(Read("旧", "前"), Read("新", "後"), CompareOptions.Default);
        CollectionAssert.AreEqual(new[] { "図 Modified 1", "旧 Deleted 1", "新 Added 1" }, book.Sheets.Select(s => $"{s.Name} {s.Kind} {s.Differences.Length}").ToArray());
        foreach (var sheet in book.Sheets) Assert.HasCount(4, sheet.Rows);
    }

    // ---- 描画 ----

    [TestMethod]
    public void 図形を表の上に描き違う文字を濃い黄色にする()
    {
        var book = Compare([XlsxBuilder.Shape("四角形 1", "処理を始める", 5, 0, 7, 2), XlsxBuilder.Shape("四角形 2", "同じ", 9, 0, 11, 2)],
            [XlsxBuilder.Shape("四角形 1", "処理を終える", 5, 0, 7, 2), XlsxBuilder.Shape("四角形 2", "同じ", 9, 0, 11, 2)]);
        var (painter, recorder, fitter) = CreatePainter(book);
        painter.Draw(recorder, fitter, Side.Right, new Box(0, 0, 600, 400), new GridState(0, 0, book.Sheets[0].Differences[0]));

        var box = painter.Layout.GetShapeBox(Side.Right, 0);
        Assert.AreEqual(0, box.X);
        Assert.AreEqual(painter.Layout.GetRowTop(5), box.Y);
        Assert.HasCount(1, recorder.Fills.Where(f => f.Color == Theme.Difference.Pale));
        Assert.AreEqual(2 * 13, recorder.Fills.Single(f => f.Color == Theme.Difference.Strong).Box.Width, 0.001, "違うのは「終え」の2文字");
        Assert.AreEqual(0, recorder.ClipDepth);

        var body = painter.GetBody(new Box(0, 0, 600, 400));
        Assert.AreEqual(body.Y + box.Y - 1, recorder.Fills.First(f => f.Color == Theme.Current).Box.Y, 0.001, "現在の差分の枠は、図形を囲む");
    }

    [TestMethod]
    public void 塗りつぶしのない図形は文字の上だけで選べる()
    {
        var shapes = new[] { XlsxBuilder.Shape("枠", "見出し", 0, 0, 10, 8, isFilled: false), XlsxBuilder.Shape("中", "中の図形", 2, 2, 4, 4) };
        var (painter, _, fitter) = CreatePainter(Compare(shapes, shapes));
        var frame = painter.Layout.GetShapeBox(Side.Left, 0);
        var inner = painter.Layout.GetShapeBox(Side.Left, 1);
        Assert.AreEqual(-1, painter.FindShape(Side.Left, frame.Right - 5, frame.Bottom - 5, fitter), "枠の中の何もないところでは、下のセルを選ぶ");
        Assert.AreEqual(0, painter.FindShape(Side.Left, 10, frame.Height / 2, fitter));
        Assert.AreEqual(1, painter.FindShape(Side.Left, inner.X + 3, inner.Y + 3, fitter));
        Assert.AreEqual("中の図形", painter.CreateTabSeparatedText(new CellRange(Side.Left, 2, 2, 2, 2, Shape: 1)));
    }

    private static (GridPainter Painter, DrawRecorder Recorder, TextFitter Fitter) CreatePainter(WorkbookComparison book)
    {
        var recorder = new DrawRecorder();
        return (new GridPainter(book, book.Sheets[0], new GridLayout(book, book.Sheets[0], 1, 1)), recorder, new TextFitter(c => recorder.GetAdvance(c)));
    }
}
