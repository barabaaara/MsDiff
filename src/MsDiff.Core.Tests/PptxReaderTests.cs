using MsDiff.Core.Model;
using MsDiff.Core.Reading;
using static MsDiff.Core.Tests.PptxBuilder;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class PptxReaderTests
{
    private static Document Read(PptxBuilder builder)
    {
        using var files = new TestFiles();
        return PptxReader.Read(builder.Save(files));
    }

    private static string[] Describe(Document document) => [.. document.Items.Select(i => i.Kind switch
    {
        DocItemKind.Slide => $"{i.Cells[0].Numbers[0].Text}:{i.Text}",
        DocItemKind.TableRow => string.Join("|", i.Cells.Select(c => c.Text)),
        _ => string.Concat(new string('>', i.IndentLevel), string.Concat(i.Cells[0].Numbers.Select(n => n.Text + " ")), i.Text),
    })];

    [TestMethod]
    public void スライドを表示する順に読みタイトルと図形とノートの順に並べる()
    {
        var document = Read(new PptxBuilder().AddSlide("表紙", Shape("テキスト 2", "第1版"))
            .AddSlide("処理の流れ", "補足の説明", false, Shape("四角形 2", "取込処理", "1時間ごとに実行"), Shape("矢印 3", "")).AddSlide(null, Shape("四角形 1", "本文")));
        CollectionAssert.AreEqual(new[] { "スライド 1:表紙", "［テキスト 2］", "第1版", "スライド 2:処理の流れ", "［四角形 2］", "取込処理", "1時間ごとに実行", "［ノート］", "補足の説明", "スライド 3:", "［四角形 1］", "本文" },
            Describe(document), "文字のない図形は出さない");
        CollectionAssert.AreEqual(new[] { "表紙", "処理の流れ", "" }, document.Slides.Select(s => s.Title).ToArray());
        CollectionAssert.AreEqual(new[] { (0, 3), (3, 6), (9, 3) }, document.Slides.Select(s => (s.FirstItem, s.ItemCount)).ToArray());
    }

    [TestMethod]
    public void 非表示のスライドとグループの中の図形を読む()
    {
        var document = Read(new PptxBuilder().AddSlide("参考", null, true, Group("グループ 5", Shape("四角形 2", "中の文字"), Group("グループ 6", Shape("四角形 3", "さらに中の文字")))));
        CollectionAssert.AreEqual(new[] { "スライド 1（非表示）:参考", "［四角形 2］", "中の文字", "［四角形 3］", "さらに中の文字" }, Describe(document));
        Assert.IsTrue(document.Slides[0].IsHidden);
    }

    [TestMethod]
    public void 表の幅と結合を読む()
    {
        static string Cell(string text, string attributes = "") => $"<a:tc {attributes}><a:txBody><a:bodyPr/>{Paragraph(text)}</a:txBody></a:tc>";
        var document = Read(new PptxBuilder().AddSlide("表", TableXml("表 4", [1000, 3000],
            $"<a:tr>{Cell("見出し", "gridSpan=\"2\"")}{Cell("", "hMerge=\"1\"")}</a:tr><a:tr>{Cell("工程")}{Cell("担当\n者")}</a:tr>")));
        CollectionAssert.AreEqual(new[] { "スライド 1:表", "［表 4］", "見出し", "工程|担当\n者" }, Describe(document));
        CollectionAssert.AreEqual(new[] { 0.25, 0.75 }, document.Items[3].Cells.Select(c => c.Width).ToArray());
        Assert.AreEqual(1, document.Items[2].Cells[0].Width);
    }

    [TestMethod]
    public void 箇条書きの深さと自動の番号を読む()
    {
        const string period = "<a:buAutoNum type=\"arabicPeriod\"/>";
        var document = Read(new PptxBuilder().AddSlide("手順", ShapeXml("内容 2",
            Paragraph("a", 0, period), Paragraph("b", 1, "<a:buAutoNum type=\"alphaLcParenR\"/>"), Paragraph("c", 1, "<a:buAutoNum type=\"alphaLcParenR\"/>"),
            Paragraph("", 0, period), Paragraph("d", 0, period), Paragraph("番号なし"), Paragraph("e", 0, period),
            Paragraph("f", 0, "<a:buAutoNum type=\"circleNumDbPlain\" startAt=\"3\"/>"))));
        CollectionAssert.AreEqual(new[] { "1. a", ">a) b", ">b) c", "", "2. d", "番号なし", "1. e", "③ f" }, Describe(document)[2..]);
        Assert.AreEqual("a", document.Items[2].Text, "番号は、比べる文字に含めない");
    }

    [TestMethod]
    [DataRow("arabicParenBoth", "(4)")]
    [DataRow("arabicPlain", "4")]
    [DataRow("romanUcPeriod", "IV.")]
    [DataRow("alphaUcPeriod", "D.")]
    [DataRow("arabicDbPeriod", "４．")]
    [DataRow("ea1JpnKorPlain", "四")]
    public void 番号の種類ごとの文字にする(string type, string expected)
    {
        var document = Read(new PptxBuilder().AddSlide("a", ShapeXml("内容 2", Paragraph("b", 0, $"<a:buAutoNum type=\"{type}\" startAt=\"4\"/>"))));
        Assert.AreEqual(expected, document.Items[2].Cells[0].Numbers[0].Text);
    }

    [TestMethod]
    public void スライド番号と自動の日付は読まずフッターは最後に置く()
    {
        static string Field(string type, string text) => $"<a:p><a:fld id=\"{{0}}\" type=\"{type}\"><a:rPr/><a:t>{text}</a:t></a:fld></a:p>";
        var document = Read(new PptxBuilder().AddSlide("a", Placeholder("sldNum", "スライド番号 4", "12"), Placeholder("ftr", "フッター 5", "設計書 第1版"),
            ShapeXml("日付 6", Field("datetime1", "2026/12/30")), ShapeXml("番号 7", "<a:p><a:r><a:t>ページ</a:t></a:r><a:fld type=\"slidenum\"><a:t>3</a:t></a:fld></a:p>")));
        CollectionAssert.AreEqual(new[] { "スライド 1:a", "［番号 7］", "ページ", "［フッター 5］", "設計書 第1版" }, Describe(document));
    }

    [TestMethod]
    public void 画像とグラフの数を知らせ新旧2種類の書き方を二重に数えない()
    {
        const string chart = "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"5\" name=\"グラフ 4\"/></p:nvGraphicFramePr><a:graphic><a:graphicData><c:chart xmlns:c=\"urn:c\" r:id=\"rId9\"/></a:graphicData></a:graphic></p:graphicFrame>";
        const string picture = "<p:pic><p:nvPicPr><p:cNvPr id=\"6\" name=\"図 5\"/></p:nvPicPr></p:pic>";
        var document = Read(new PptxBuilder().AddSlide("a", chart, picture,
            $"<mc:AlternateContent><mc:Choice Requires=\"p14\">{Shape("新しい図形", "文字")}</mc:Choice><mc:Fallback>{Shape("古い図形", "文字")}{picture}</mc:Fallback></mc:AlternateContent>"));
        CollectionAssert.AreEqual(new[] { "スライド 1:a", "［新しい図形］", "文字" }, Describe(document));
        Assert.AreEqual(new ReadNote(NoteKind.Picture, "", 2), document.Notes.Single());
    }

    [TestMethod]
    public void 段落の元の位置を記録する()
    {
        var document = Read(new PptxBuilder().AddSlide("一行目\n二行目", "ノート", false, Shape("四角形 2", "a", "b"), Table("表 3", [1, 1], ["c", "d"])));
        CollectionAssert.AreEqual(new[] { new SourceRange("ppt/slides/slide1.xml", 0, 1), new SourceRange("ppt/slides/slide1.xml", 1, 1), new SourceRange("ppt/slides/slide1.xml", 2, 1),
            new SourceRange("ppt/slides/slide1.xml", 3, 1), new SourceRange("ppt/slides/slide1.xml", 4, 1), new SourceRange("ppt/notesSlides/notes0.xml", 1, 1) },
            document.Items.Where(i => i.Kind != DocItemKind.Label).SelectMany(i => i.Cells).Select(c => c.Source).ToArray());
        Assert.AreEqual("一行目\n二行目", document.Slides[0].Title);
    }

    [TestMethod]
    public void 壊れたスライドがあってもほかは読む()
    {
        var document = Read(new PptxBuilder().AddSlide("a").AddSlide("b", "<p:sp>").AddSlide("c", Shape("四角形 2", "本文")));
        CollectionAssert.AreEqual(new[] { "スライド 1:a", "スライド 2:", "スライド 3:c", "［四角形 2］", "本文" }, Describe(document));
        Assert.AreEqual(new ReadNote(NoteKind.UnreadablePart, "スライド2"), document.Notes.Single());
    }
}
