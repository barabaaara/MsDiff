using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

/// <summary>Wordの文書の折り返しと配置と描画。</summary>
[TestClass]
public sealed class DocumentRenderingTests
{
    private const double Width = 400;

    private static readonly Box Pane = new(0, 0, Width, 300);

    private static DocumentComparison Compare(DocxBuilder left, DocxBuilder right)
    {
        using var files = new TestFiles();
        return DocumentComparer.Compare(DocxReader.Read(left.Save(files, "l.docx")), DocxReader.Read(right.Save(files, "r.docx")), CompareOptions.Default);
    }

    private static DocumentLayout CreateLayout(DocumentComparison document, double leftWidth = Width, double rightWidth = Width, double pixelsPerDip = 1) =>
        new(document, leftWidth, rightWidth, 1, pixelsPerDip, new LineBreaker(DrawRecorder.GetWidth), new LineBreaker(DrawRecorder.GetWidth));

    private static (DrawRecorder Left, DrawRecorder Right) Draw(DocumentComparison document, DocumentLayout layout, GridState state = default)
    {
        var painter = new DocumentPainter(document, CompareOptions.Default, layout);
        var (left, right) = (new DrawRecorder(), new DrawRecorder());
        painter.Draw(left, Side.Left, Pane, state);
        painter.Draw(right, Side.Right, Pane, state);
        Assert.AreEqual(0, left.ClipDepth);
        return (left, right);
    }

    // ---- 折り返し ----

    [TestMethod]
    [DataRow("あいうえおかきくけこ", 4, "あいうえ|おかきく|けこ", DisplayName = "幅で折る")]
    [DataRow("あいうえ。おかきく", 4, "あいう|え。おか|きく", DisplayName = "句点を行の先頭に置かない")]
    [DataRow("あいう「えおか」き", 4, "あいう|「えお|か」き", DisplayName = "開き括弧を行の末尾に置かない")]
    [DataRow("値はUTF-8とする", 4, "値は|UTF-8と|する", DisplayName = "単語の途中で折らない")]
    [DataRow("abcdefghijkl", 4, "abcdefgh|ijkl", DisplayName = "長い単語は途中で折る")]
    [DataRow("一行目\n\n三行目", 4, "一行目||三行目", DisplayName = "改行で分ける")]
    [DataRow("", 4, "", DisplayName = "空の段落も1行にする")]
    [DataRow("項目\t値\t備考", 12, "項目\t値\t備考", DisplayName = "タブは次の区切りまで進む")]
    [DataRow("𠮷野家𠮷野", 2, "𠮷野|家𠮷|野", DisplayName = "2つの符号で表す文字を分けない")]
    public void 折り返す(string text, double width, string expected)
    {
        var lines = new List<TextRange>();
        new LineBreaker(DrawRecorder.GetWidth).Break(text, 0, text.Length, width, lines);
        Assert.AreEqual(expected, string.Join("|", lines.Select(l => text.Substring(l.Start, l.Length))));
    }

    [TestMethod]
    public void 幅がなくても1文字ずつ進む()
    {
        var lines = new List<TextRange>();
        new LineBreaker(DrawRecorder.GetWidth).Break("あいう", 0, 3, 0, lines);
        Assert.HasCount(3, lines);
    }

    // ---- 配置 ----

    [TestMethod]
    public void 対応する項目は高いほうに合わせて揃える()
    {
        var longText = "処理の結果を一覧に出力し、担当者が内容を確認してから登録する。" + new string('追', 40);
        var document = Compare(new DocxBuilder().AddParagraph("処理の結果を一覧に出力し、担当者が内容を確認してから登録する。").AddParagraph("次の段落"),
            new DocxBuilder().AddParagraph(longText).AddParagraph("次の段落"));
        var layout = CreateLayout(document);
        var (left, right) = Draw(document, layout);
        Assert.IsGreaterThan(left.Texts.Count, right.Texts.Count, "右は折り返しが多い");
        Assert.AreEqual(right.Texts.Single(t => t.Text == "次の段落").Top, left.Texts.Single(t => t.Text == "次の段落").Top);
    }

    [TestMethod]
    public void 左右の幅が違うときも位置が揃う()
    {
        var builder = new DocxBuilder().AddParagraph(new string('長', 60)).AddParagraph("次");
        var document = Compare(builder, builder);
        var narrow = CreateLayout(document, leftWidth: 200, rightWidth: 600);
        Assert.IsGreaterThan(CreateLayout(document, 600, 600).GetRowTop(1), narrow.GetRowTop(1));
        Assert.AreEqual(CreateLayout(document, 600, 200).GetRowTop(1), narrow.GetRowTop(1));
    }

    [TestMethod]
    public void 項目の位置は画面のピクセルに揃う()
    {
        var builder = new DocxBuilder().AddParagraph("見出し", "1").AddParagraph("本文").AddTable(["a", "b"], ["c", "d"]).AddParagraph("");
        var layout = CreateLayout(Compare(builder, builder), pixelsPerDip: 1.25);
        for (var row = 0; row <= layout.RowCount; row++) AssertIsWhole(layout.GetRowTop(row));
        foreach (var cell in layout.GetCells(Side.Left, 2))
        {
            AssertIsWhole(cell.X);
            AssertIsWhole(cell.X + cell.Width);
            AssertIsWhole(cell.TextY);
        }

        static void AssertIsWhole(double value) => Assert.AreEqual(Math.Round(value * 1.25), value * 1.25, 0.0001);
    }

    [TestMethod]
    public void 押した位置のセルが分かる()
    {
        var document = Compare(new DocxBuilder().AddParagraph("前").AddTable([1000, 3000], [["a", "b"]]), new DocxBuilder().AddParagraph("前").AddTable([1000, 3000], [["a", "b"], ["c", "d"]]));
        var layout = CreateLayout(document);
        Assert.AreEqual(0, layout.FindCell(Side.Left, 0, 390), "段落は1つ");
        Assert.AreEqual(0, layout.FindCell(Side.Left, 1, 50));
        Assert.AreEqual(1, layout.FindCell(Side.Left, 1, 150));
        Assert.AreEqual(1, layout.FindCell(Side.Left, 1, 999), "右の余白は最後のセルとする");
        Assert.AreEqual(1, layout.FindCell(Side.Left, 2, 150), "左にない行は、右の行の形で探す");
    }

    // ---- 描画 ----

    [TestMethod]
    public void 段落の違う文字を濃い黄色にする()
    {
        var document = Compare(new DocxBuilder().AddParagraph("結果をファイルに出力する。").AddParagraph("同じ"), new DocxBuilder().AddParagraph("結果をファイルに登録する。").AddParagraph("同じ"));
        var (left, right) = Draw(document, CreateLayout(document));
        foreach (var side in new[] { left, right })
        {
            Assert.HasCount(1, side.Fills.Where(f => f.Color == Theme.Difference.Pale), "段落の全体は薄い色");
            var changed = side.Fills.Single(f => f.Color == Theme.Difference.Strong).Box;
            Assert.AreEqual(2 * 14, changed.Width, 0.001, "2文字分");
            Assert.AreEqual(side.Texts[0].X + 8 * 14, changed.X, 0.001, "8文字目の後");
        }
    }

    [TestMethod]
    public void 表は違うセルだけに色を付け片側にない行は灰色にする()
    {
        var document = Compare(new DocxBuilder().AddTable(["1", "処理日", "－"], ["2", "備考", "－"]),
            new DocxBuilder().AddTable(["1", "処理日", "○"], ["2", "備考", "－"], ["3", "区分", "○"]));
        var layout = CreateLayout(document);
        var (left, right) = Draw(document, layout);
        var cell = layout.GetCells(Side.Left, 0)[2];
        foreach (var side in new[] { left, right })
        {
            var box = side.Fills.Single(f => f.Color == Theme.Difference.Strong).Box;
            Assert.AreEqual((cell.X, cell.Width), (box.X, box.Width));
        }

        Assert.HasCount(1, left.Fills.Where(f => f.Color == Theme.Filler));
        Assert.HasCount(1, right.Fills.Where(f => f.Color == Theme.Difference.Pale));
    }

    [TestMethod]
    public void 見出しは太字で大きくし本文と図形は普通の太さにする()
    {
        var builder = new DocxBuilder().AddParagraph("章", "1").AddParagraph("節", "2").AddShape("本文", "図形の文字");
        var document = Compare(builder, builder);
        var layout = CreateLayout(document);
        var (left, _) = Draw(document, layout);
        CollectionAssert.AreEqual(new[] { "章", "節" }, left.Texts.Where(t => t.IsBold).Select(t => t.Text).ToArray());
        var sizes = document.Left.Items.Take(3).Select(layout.GetFontSize).ToArray();
        CollectionAssert.AreEqual(sizes.OrderDescending().Distinct().ToArray(), sizes);
        Assert.IsGreaterThan(left.Texts.Single(t => t.Text == "本文").X, left.Texts.Single(t => t.Text == "図形の文字").X, "図形の文字は字下げする");
    }

    [TestMethod]
    public void 見えている項目だけを描く()
    {
        var builder = new DocxBuilder();
        for (var i = 0; i < 3000; i++) builder.AddParagraph($"段落{i}");
        var document = Compare(builder, builder);
        var layout = CreateLayout(document);
        var (left, _) = Draw(document, layout, new GridState(0, 3000));
        Assert.IsLessThan(20, left.Texts.Count);
        Assert.AreEqual($"段落{layout.FindRow(3000)}", left.Texts[0].Text);
    }

    // ---- 段落番号 ----

    [TestMethod]
    public void 段落番号を灰色で出し文字は番号の右で折り返す()
    {
        var builder = new DocxBuilder().AddNumbering(DocxBuilder.StandardNumbering).AddNumbered(new string('長', 40)).AddParagraph("番号のない段落");
        var document = Compare(builder, builder);
        var (left, _) = Draw(document, CreateLayout(document));
        var number = left.Texts.Single(t => t.Text == "1.");
        var lines = left.Texts.Where(t => t.Text.StartsWith('長')).ToArray();
        Assert.AreEqual((Theme.NumberText, Theme.Text), (number.Color, lines[0].Color));
        Assert.AreEqual(number.Top, lines[0].Top);
        Assert.IsGreaterThan(1, lines.Length);
        Assert.AreEqual(number.X + 1.5 * 14, lines[0].X, 0.5, "番号の幅と、すき間の分だけ右");
        Assert.IsTrue(lines.All(l => l.X == lines[0].X), "2行目以降も同じ位置から始める");
        Assert.AreEqual(number.X, left.Texts.Single(t => t.Text == "番号のない段落").X);
    }

    [TestMethod]
    public void 番号の付いた段落でも違う文字の位置に色を付ける()
    {
        DocxBuilder Create(string text) => new DocxBuilder().AddNumbering(DocxBuilder.StandardNumbering).AddNumbered(text);
        var document = Compare(Create("結果をファイルに出力する。"), Create("結果をファイルに登録する。"));
        var (left, _) = Draw(document, CreateLayout(document));
        Assert.AreEqual(left.Texts.Single(t => t.Text.StartsWith("結果")).X + 8 * 14, left.Fills.Single(f => f.Color == Theme.Difference.Strong).Box.X, 0.001);
    }

    [TestMethod]
    public void 表の番号だけのセルと狭いセルにも番号を出す()
    {
        static string Cell(string text, int level) => $"<w:tc>{DocxBuilder.CreateNumbered(text, level: level)}</w:tc>";
        var builder = new DocxBuilder().AddNumbering(DocxBuilder.StandardNumbering).AddXml("<w:tbl><w:tblGrid><w:gridCol w:w=\"1000\"/><w:gridCol w:w=\"800\"/><w:gridCol w:w=\"7000\"/></w:tblGrid>"
            + $"<w:tr>{Cell("", 0)}{Cell("狭い", 1)}{Cell("広い", 1)}</w:tr></w:tbl>");
        var document = Compare(builder, builder);
        var layout = CreateLayout(document);
        var (left, _) = Draw(document, layout);
        CollectionAssert.AreEqual(new[] { "1.", "1.1", "狭", "い", "1.2", "広い" }, left.Texts.Select(t => t.Text).ToArray());
        Assert.AreEqual(left.Texts[1].X, left.Texts[2].X, "狭いセルでは、番号の次の行から文字を出す");
        Assert.IsGreaterThan(left.Texts[1].Top, left.Texts[2].Top);
        Assert.IsGreaterThan(3 * 21, layout.GetRowTop(1), "番号の行も高さに含める");
    }

    [TestMethod]
    public void 番号は詳細欄の題名に出しコピーには含めない()
    {
        var builder = new DocxBuilder().AddNumbering(DocxBuilder.StandardNumbering + "<w:abstractNum w:abstractNumId=\"9\"><w:lvl w:ilvl=\"0\"><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"・\"/></w:lvl></w:abstractNum><w:num w:numId=\"9\"><w:abstractNumId w:val=\"9\"/></w:num>")
            .AddNumbered("概要").AddNumbered("前提", level: 1).AddNumbered("記号", 9);
        var document = Compare(builder, builder);
        string GetTitle(int row) => CellDetail.Create(document, row, Side.Left, 0, CompareOptions.Default).Left.Title;
        Assert.AreEqual("左 1.1（段落）", GetTitle(1));
        Assert.AreEqual("左（段落）", GetTitle(2), "記号だけの箇条書きは、場所の目印にならない");
        Assert.AreEqual("概要\r\n前提\r\n記号", new DocumentPainter(document, CompareOptions.Default, CreateLayout(document)).CreateText(new CellRange(Side.Left, 0, 0, 2, 0)));
    }

    // ---- 選択 ----

    [TestMethod]
    public void 選んだ範囲を貼り付けられる文字にする()
    {
        var document = Compare(new DocxBuilder().AddParagraph("一行目\n二行目").AddTable(["a", "b"]).AddShape("本文", "図形"),
            new DocxBuilder().AddParagraph("一行目\n二行目").AddParagraph("追加").AddTable(["a", "b"]).AddShape("本文", "図形"));
        var painter = new DocumentPainter(document, CompareOptions.Default, CreateLayout(document));
        Assert.AreEqual("一行目\r\n二行目\r\na\tb\r\n本文\r\n図形", painter.CreateText(new CellRange(Side.Left, 0, 0, document.Rows.Length - 1, 0)), "左にない段落と、区切りの見出しは含めない");
        Assert.AreEqual("b", painter.CreateText(new CellRange(Side.Left, 2, 1, 2, 1)), "1つだけならセルの文字");
        Assert.AreEqual("", painter.CreateText(new CellRange(Side.Left, 1, 0, 1, 0)));
    }

    [TestMethod]
    public void 選んだセルは対応する反対側のセルにも枠を付ける()
    {
        var document = Compare(new DocxBuilder().AddTable(["番号", "説明"]), new DocxBuilder().AddTable(["番号", "区分", "説明"]));
        var layout = CreateLayout(document);
        var (left, right) = Draw(document, layout, new GridState(0, 0, null, new CellRange(Side.Left, 0, 1, 0, 1)));
        Assert.AreEqual(layout.GetCells(Side.Left, 0)[1].X, left.Fills.First(f => f.Color == Theme.Current).Box.X);
        Assert.AreEqual(layout.GetCells(Side.Right, 0)[2].X, right.Fills.First(f => f.Color == Theme.Current).Box.X);

        (left, right) = Draw(document, layout, new GridState(0, 0, null, new CellRange(Side.Right, 0, 1, 0, 1)));
        Assert.IsFalse(left.Fills.Any(f => f.Color == Theme.Current), "足した列のセルには、対応するセルがない");
        Assert.HasCount(4, right.Fills.Where(f => f.Color == Theme.Current));
    }

    [TestMethod]
    public void 詳細欄に種類と全文と違う文字を出す()
    {
        var document = Compare(new DocxBuilder().AddParagraph("概要の説明", "1").AddTable(["番号", "結果を出力する"]).AddParagraph("消す段落"),
            new DocxBuilder().AddParagraph("概要の補足", "1").AddTable(["番号", "結果を登録する"]));
        (CellDetailSide Left, CellDetailSide Right) Create(int row, int cell, Side side = Side.Left) => CellDetail.Create(document, row, side, cell, CompareOptions.Default);

        var (left, right) = Create(0, 0);
        Assert.AreEqual("左（見出し1）", left.Title);
        Assert.AreEqual("概要の補足", right.Text);
        (left, right) = Create(1, 1);
        Assert.AreEqual("左（表の2列目）", left.Title);
        Assert.AreEqual(new TextRange(3, 2), right.Ranges.Single());
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            (left, right) = Create(2, 0, side);
            Assert.AreEqual("消す段落", left.Text, "右の灰色の部分を押しても、左の内容を出す");
            Assert.AreEqual("右　対応する箇所なし", right.Title);
        }
    }
}
