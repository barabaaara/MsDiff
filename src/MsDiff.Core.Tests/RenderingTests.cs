using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class RenderingTests
{
    private static readonly Box Pane = new(0, 0, 600, 300);

    private static (DrawRecorder Left, DrawRecorder Right, GridLayout Layout) Draw(string leftXml, string rightXml, double scrollX = 0, double scrollY = 0)
    {
        using var files = new TestFiles();
        const string styles = "<fonts><font><sz val=\"11\"/><name val=\"游ゴシック\"/></font></fonts><cellXfs><xf numFmtId=\"0\"/><xf numFmtId=\"0\"><alignment wrapText=\"1\"/></xf></cellXfs>";
        var book = WorkbookComparer.Compare(
            XlsxReader.Read(new XlsxBuilder { StylesXml = styles }.AddSheetXml("表", leftXml).Save(files, "l.xlsx")),
            XlsxReader.Read(new XlsxBuilder { StylesXml = styles }.AddSheetXml("表", rightXml).Save(files, "r.xlsx")), CompareOptions.Default);
        var layout = new GridLayout(book, book.Sheets[0], 1, 1.25);
        var painter = new GridPainter(book, book.Sheets[0], layout);
        var result = (Left: new DrawRecorder(), Right: new DrawRecorder());
        painter.Draw(result.Left, new TextFitter(c => result.Left.GetAdvance(c)), Side.Left, Pane, new GridState(scrollX, scrollY));
        painter.Draw(result.Right, new TextFitter(c => result.Right.GetAdvance(c)), Side.Right, Pane, new GridState(scrollX, scrollY));
        Assert.AreEqual(0, result.Left.ClipDepth);
        return (result.Left, result.Right, layout);
    }

    private static string Cell(string at, string text, int style = 0) => $"<c r=\"{at}\" s=\"{style}\" t=\"str\"><v>{text}</v></c>";

    private static string Rows(params string[] rows) => $"<sheetData>{string.Concat(rows.Select((r, i) => $"<row r=\"{i + 1}\">{r}</row>"))}</sheetData>";

    [TestMethod]
    public void 違うセルだけを左右とも濃い黄色にする()
    {
        var (left, right, layout) = Draw(Rows(Cell("A1", "a") + Cell("B1", "b")), Rows(Cell("A1", "a") + Cell("B1", "c")));
        foreach (var side in new[] { left, right })
        {
            var box = side.Fills.Single(f => f.Color == Theme.Difference.Strong).Box;
            Assert.AreEqual(layout.HeaderWidth + layout.GetColumnLeft(1), box.X, 0.001);
        }
    }

    [TestMethod]
    public void 片側にしかない行は反対側を灰色にして位置を揃える()
    {
        var (left, right, _) = Draw(Rows(Cell("A1", "a"), Cell("A2", "c")), Rows(Cell("A1", "a"), Cell("A2", "追加した行"), Cell("A3", "c")));
        Assert.HasCount(1, left.Fills.Where(f => f.Color == Theme.Filler));
        Assert.HasCount(1, right.Fills.Where(f => f.Color == Theme.Difference.Pale));
        Assert.AreEqual(right.Texts.Single(t => t.Text == "c").Top, left.Texts.Single(t => t.Text == "c").Top, 0.001);
    }

    [TestMethod]
    public void 長い文字列は空いた隣のセルにはみ出し値のあるセルの手前で切る()
    {
        const string longText = "とても長い説明の文章がここに入っていて一つのセルには収まらない";
        var (left, _, _) = Draw(Rows(Cell("A1", longText) + Cell("J1", "x"), Cell("A2", longText) + Cell("B2", "x")), Rows());
        var texts = left.Texts.Where(t => t.Text.StartsWith("とても")).ToArray();
        Assert.AreEqual(longText, texts[0].Text);
        Assert.IsLessThan(longText.Length, texts[1].Text.Length);
    }

    [TestMethod]
    public void 左に隠れた列からはみ出した文字も描く()
    {
        const string longText = "とても長い説明の文章がここに入っていて一つのセルには収まらない";
        var (left, _, _) = Draw(Rows(Cell("A1", longText) + Cell("Z1", "x")), Rows(), scrollX: 100);
        Assert.HasCount(1, left.Texts.Where(t => t.Text == longText && t.X < 0));
    }

    [TestMethod]
    public void 入りきらない数値は途中で切らずに記号で埋める()
    {
        var (left, _, _) = Draw(Rows("<c r=\"A1\"><v>123456789012</v></c>") + "", Rows());
        Assert.IsTrue(left.Texts.Any(t => t.Text.StartsWith('#')) || left.Texts.Any(t => t.Text == "123456789012"));
        Assert.IsFalse(left.Texts.Any(t => t.Text.Length is > 1 and < 12 && "123456789012".StartsWith(t.Text) && t.Text != "1"));
    }

    [TestMethod]
    public void 結合セルは1つの枠として描き折り返しは枠の幅に従う()
    {
        var xml = Rows(Cell("A1", "折り返して表示する少し長めの説明の文章", 1) + Cell("D1", "右"), "", "") + "<mergeCells><mergeCell ref=\"A1:B3\"/></mergeCells>";
        var (left, _, layout) = Draw(xml, xml);
        var merged = left.Fills.Where(f => f.Color == Theme.Background && f.Box.Width < Pane.Width).ToArray();
        Assert.HasCount(1, merged);
        Assert.AreEqual(layout.GetColumnLeft(2), merged[0].Box.Width, 0.001);
        Assert.IsGreaterThan(1, left.Texts.Count(t => t.X < layout.HeaderWidth + layout.GetColumnLeft(2) && t.X > layout.HeaderWidth && t.Top > layout.HeaderHeight));
    }

    [TestMethod]
    public void 見えている行だけを描く()
    {
        var rows = Rows([.. Enumerable.Range(1, 5000).Select(i => Cell($"A{i}", $"行{i}"))]);
        var (left, _, layout) = Draw(rows, rows, scrollY: 2000);
        Assert.IsLessThan(40, left.Texts.Count(t => t.Text.StartsWith("行")));
        Assert.AreEqual(5000, layout.RowCount);
        Assert.IsTrue(left.Texts.Any(t => t.Text == $"行{layout.FindRow(2000) + 1}"));
    }

    [TestMethod]
    public void 行と列の位置は画面のピクセルに揃う()
    {
        var (_, _, layout) = Draw(Rows(Cell("A1", "a") + Cell("C1", "b")), Rows());
        for (var i = 0; i <= layout.ColumnCount; i++)
        {
            var pixels = layout.GetColumnLeft(i) * 1.25;
            Assert.AreEqual(Math.Round(pixels), pixels, 0.0001);
        }
    }

    private static (WorkbookComparison Book, GridPainter Painter) CreatePainter(object?[][] left, object?[][] right)
    {
        using var files = new TestFiles();
        var book = WorkbookComparer.Compare(XlsxReader.Read(new XlsxBuilder().AddSheet("表", left).Save(files, "l.xlsx")),
            XlsxReader.Read(new XlsxBuilder().AddSheet("表", right).Save(files, "r.xlsx")), CompareOptions.Default);
        return (book, new GridPainter(book, book.Sheets[0], new GridLayout(book, book.Sheets[0], 1, 1)));
    }

    [TestMethod]
    public void 選んだ範囲をExcelに貼り付けられる文字にする()
    {
        var (_, painter) = CreatePainter([["番号", "説明"], [1, "一行目\n二行目"], [3, "\"引用\""]], [["番号", "説明"], [1, "一行目\n二行目"], [2, "追加"], [3, "\"引用\""]]);
        var all = new CellRange(Side.Left, 0, 0, 3, 1);
        Assert.AreEqual("番号\t説明\r\n1\t\"一行目\n二行目\"\r\n3\t\"\"\"引用\"\"\"", painter.CreateTabSeparatedText(all), "左にない行は含めない");
        Assert.AreEqual("2\t追加", painter.CreateTabSeparatedText(new CellRange(Side.Right, 2, 0, 2, 1)));
    }

    [TestMethod]
    public void 範囲の選択は選んだ側だけに色を重ね1つのセルなら両側に枠を付ける()
    {
        var (_, painter) = CreatePainter([[1, 2], [3, 4]], [[1, 2], [3, 4]]);
        (int Overlay, int Frame) Count(Side side, CellRange range)
        {
            var recorder = new DrawRecorder();
            painter.Draw(recorder, new TextFitter(c => recorder.GetAdvance(c)), side, Pane, new GridState(0, 0, null, range));
            return (recorder.Fills.Count(f => f.Color == Theme.Selection), recorder.Fills.Count(f => f.Color == Theme.Current));
        }

        var range = CellRange.Between(Side.Left, (1, 1), (0, 0));
        Assert.AreEqual((1, 4), Count(Side.Left, range));
        Assert.AreEqual((0, 0), Count(Side.Right, range));
        var single = CellRange.Between(Side.Left, (1, 1), (1, 1));
        Assert.AreEqual((0, 4), Count(Side.Left, single));
        Assert.AreEqual((0, 4), Count(Side.Right, single));
    }

    [TestMethod]
    public void 詳細欄には全文と違う文字と場所を出す()
    {
        var (book, _) = CreatePainter([["結果を出力する", 1.001, "同じ"]], [["結果を登録する", 1.002, "同じ"]]);
        (CellDetailSide Left, CellDetailSide Right) Create(int column) => CellDetail.Create(book, book.Sheets[0], 0, column, CompareOptions.Default);

        var (left, right) = Create(0);
        Assert.AreEqual("左 A1（文字列）", left.Title);
        Assert.AreEqual(new TextRange(3, 2), left.Ranges.Single());
        Assert.AreEqual("結果を登録する", right.Text);
        Assert.AreEqual(new TextRange(0, 5), Create(1).Left.Ranges.Single(), "数値は全体を示す");
        Assert.IsEmpty(Create(2).Left.Ranges);
    }

    [TestMethod]
    public void 見た目が同じで値が違うときは内部の値を出す()
    {
        using var files = new TestFiles();
        Workbook Read(string value, string name) => XlsxReader.Read(new XlsxBuilder { StylesXml = "<cellXfs><xf numFmtId=\"2\"/></cellXfs>" }
            .AddSheetXml("表", $"<sheetData><row r=\"1\"><c r=\"A1\" s=\"0\"><v>{value}</v></c></row></sheetData>").Save(files, name));
        var book = WorkbookComparer.Compare(Read("1.001", "l.xlsx"), Read("1.002", "r.xlsx"), CompareOptions.Default);
        var (left, right) = CellDetail.Create(book, book.Sheets[0], 0, 0, CompareOptions.Default);
        Assert.AreEqual("1.00", left.Text);
        Assert.AreEqual("左 A1（数値）　内部の値 1.001", left.Title);
        Assert.AreEqual("右 A1（数値）　内部の値 1.002", right.Title);
    }

    [TestMethod]
    public void 選んだ色から残りの色を作る()
    {
        Assert.IsTrue(DifferenceColors.TryParse(" #80c0ff ", out var color));
        Assert.AreEqual("#80C0FF", DifferenceColors.Format(color));
        var colors = DifferenceColors.From(color);
        Assert.IsGreaterThan(colors.Strong, colors.Pale);
        Assert.IsLessThan(colors.Strong, colors.MarkOutline);
        foreach (var text in new[] { "", "黄色", "#12345", "#1234567", "#GGGGGG" }) Assert.IsFalse(DifferenceColors.TryParse(text, out _), text);
    }

    [TestMethod]
    [DataRow(0, "A")]
    [DataRow(25, "Z")]
    [DataRow(26, "AA")]
    [DataRow(701, "ZZ")]
    [DataRow(702, "AAA")]
    public void 列番号を列記号にする(int index, string expected) => Assert.AreEqual(expected, ColumnName.Get(index));

    [TestMethod]
    public void スクロールバーの印は重なりをまとめて最低の太さを守る()
    {
        var bar = new BarLayout(500, 1_000_000, 700, Enumerable.Range(0, 50_000).Select(i => new BarMark(i * 20, 20, i)));
        Assert.HasCount(1, bar.Runs, "すべて違えば1本につながる");

        bar = new BarLayout(500, 1_000_000, 700, [new BarMark(0, 20, 0), new BarMark(500_000, 20, 1)]);
        Assert.HasCount(2, bar.Runs);
        Assert.AreEqual(3, bar.Runs[0].Length);
        Assert.AreEqual(1, bar.HitTest(254), "印の近くを押したら、その差分を返す");
        Assert.AreEqual(-1, bar.HitTest(300));
    }

    [TestMethod]
    public void つまみの位置とスクロール量は互いに変換できる()
    {
        var bar = new BarLayout(500, 10_000, 1000, []);
        Assert.AreEqual(50, bar.ThumbLength);
        Assert.AreEqual(4500, bar.GetOffset(bar.GetThumbStart(4500)), 0.001);
        Assert.AreEqual(9000, bar.GetOffset(9999));

        var small = new BarLayout(500, 300, 1000, []);
        Assert.AreEqual(500, small.ThumbLength);
        Assert.AreEqual(0, small.GetOffset(100));
    }

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(1.75)]
    public void 表とスクロールバーの位置は画面のピクセルに揃う(double pixelsPerDip)
    {
        // 端数があると、線と文字がぼやける
        foreach (var direction in Enum.GetValues<SplitDirection>())
        {
            foreach (var ratio in new[] { 0.5, 0.37 })
            {
                var layout = PaneLayout.Create(1347 / pixelsPerDip, 571 / pixelsPerDip, direction, ratio, pixelsPerDip);
                foreach (var box in new[] { layout.LeftPane, layout.RightPane, layout.LeftVertical, layout.RightVertical, layout.LeftHorizontal, layout.RightHorizontal, layout.LeftArea, layout.RightArea, layout.Splitter })
                {
                    foreach (var edge in new[] { box.X, box.Y, box.Right, box.Bottom })
                        Assert.AreEqual(Math.Round(edge * pixelsPerDip), edge * pixelsPerDip, 1e-6, $"{direction} {ratio} {box}");
                }
            }
        }
    }

    [TestMethod]
    public void 分割の向きによらず2つの表は同じ大きさになる()
    {
        foreach (var direction in Enum.GetValues<SplitDirection>())
        {
            var layout = PaneLayout.Create(1206, 806, direction);
            Assert.AreEqual(layout.LeftPane.Width, layout.RightPane.Width);
            Assert.AreEqual(layout.LeftPane.Height, layout.RightPane.Height);
        }
    }
}
