using System.IO.Compression;
using System.Xml.Linq;
using MsDiff.Core.Diff;
using MsDiff.Core.Marking;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

/// <summary>実物表示で使う、色を付けた作業用コピーのテスト。</summary>
[TestClass]
public sealed class MarkingTests
{
    private const uint Yellow = 0xFFD800;

    [TestMethod]
    public void 差分ごとに区別できる色を作る()
    {
        var used = new HashSet<uint> { 0xFFD801, 0xFFFFFE };
        var colors = new MarkColors(Yellow, 5000, used);
        var all = Enumerable.Range(0, 5000).Select(colors.GetColor).ToArray();
        Assert.HasCount(5000, all.Distinct());
        Assert.DoesNotContain(0xFFD801u, all, "元の文書で使われている色は避ける");
        for (var i = 0; i < all.Length; i++) Assert.AreEqual(i, colors.FindDifference(all[i]));
        Assert.AreEqual(-1, colors.FindDifference(0xFFFFFF));

        // 番号が少ないうちは、選んだ色とほとんど変わらない
        Assert.AreEqual(0xFFD802u, all[0]);

        Assert.AreEqual(25, colors.AnchorCodeCount);
        Assert.AreEqual(colors.GetAnchorColor(0), colors.GetAnchorColor(25));
        Assert.AreEqual(3, colors.FindAnchorCode(colors.GetAnchorColor(28)));
        Assert.AreEqual(-1, colors.FindAnchorCode(0xFFFFFF));
    }

    [TestMethod]
    public void 白に近い色を選んでも目印の色と重ならない()
    {
        var colors = new MarkColors(0xFFFFFF, 300, new HashSet<uint>());
        var all = Enumerable.Range(0, 300).Select(colors.GetColor).ToArray();
        Assert.IsTrue(all.All(c => colors.FindAnchorCode(c) < 0));
        Assert.HasCount(300, all.Distinct());
    }

    [TestMethod]
    public void 違いのある段落とセルだけに色を付ける()
    {
        using var files = new TestFiles();
        var left = new DocxBuilder().AddParagraph("同じ段落").AddParagraph("変更前の段落").AddTable(["No", "名前"], ["1", "取込"]).AddHeader("第1版").Save(files, "a.docx");
        var right = new DocxBuilder().AddParagraph("同じ段落").AddParagraph("変更後の段落").AddTable(["No", "名前"], ["1", "照合"]).AddHeader("第2版").Save(files, "b.docx");
        var before = File.ReadAllBytes(left);
        var (document, marks, copy) = Mark(files, left, right, Side.Left);

        Assert.HasCount(3, document.Differences);
        CollectionAssert.AreEqual(new[] { "変更前の段落", "取込" }, FindColored(copy, "word/document.xml", marks).Select(m => m.Text).ToArray());
        CollectionAssert.AreEqual(new[] { ("第1版", 2) }, FindColored(copy, "word/header1.xml", marks).ToArray());
        CollectionAssert.AreEqual(before, File.ReadAllBytes(left), "元のファイルは変えない");
    }

    [TestMethod]
    public void 白い文字と蛍光ペンは黄色の上で読めるように直す()
    {
        using var files = new TestFiles();
        const string Format = "<w:rPr><w:b/><w:color w:val=\"FFFFFF\"/><w:sz w:val=\"40\"/><w:highlight w:val=\"red\"/><w:lang w:val=\"ja-JP\"/></w:rPr>";
        var left = new DocxBuilder().AddXml($"<w:p><w:r>{Format}<w:t>変更前</w:t></w:r></w:p>").Save(files, "a.docx");
        var right = new DocxBuilder().AddParagraph("変更後").Save(files, "b.docx");
        var (_, _, copy) = Mark(files, left, right, Side.Left);

        // 要素の順番も、仕様で決められたとおりにする
        var properties = Load(copy, "word/document.xml").Descendants().First(e => e.Name.LocalName == "rPr").Elements().ToArray();
        CollectionAssert.AreEqual(new[] { "b", "color", "sz", "shd", "lang" }, properties.Select(e => e.Name.LocalName).ToArray());
        Assert.AreEqual("000000", properties[1].Attributes().First().Value);
    }

    [TestMethod]
    public void 図形は新旧両方の書き方に色を付ける()
    {
        using var files = new TestFiles();
        var left = new DocxBuilder().AddShape("本文", "図形1", "図形2").AddParagraph("終わり").Save(files, "a.docx");
        var right = new DocxBuilder().AddShape("本文", "図形1", "図形2を変更").AddParagraph("終わり").Save(files, "b.docx");
        var (_, marks, copy) = Mark(files, left, right, Side.Left);
        CollectionAssert.AreEqual(new[] { ("図形2", 0), ("図形2", 0) }, FindColored(copy, "word/document.xml", marks).ToArray());
    }

    [TestMethod]
    public void 変更履歴はすべて承諾した状態にする()
    {
        using var files = new TestFiles();
        const string Deleted = "<w:del w:id=\"1\" w:author=\"a\"/>";
        var left = new DocxBuilder()
            .AddXml($"<w:p>{DocxBuilder.Run("残る")}<w:del>{DocxBuilder.Run("消える").Replace("w:t", "w:delText")}</w:del><w:ins>{DocxBuilder.Run("増える")}</w:ins></w:p>")
            .AddXml($"<w:p><w:pPr><w:rPr>{Deleted}</w:rPr></w:pPr>{DocxBuilder.Run("前の段落と、")}</w:p><w:p><w:pPr><w:pStyle w:val=\"1\"/></w:pPr>{DocxBuilder.Run("後の段落")}</w:p>")
            .AddXml($"<w:tbl><w:tblPr/><w:tr><w:trPr>{Deleted}</w:trPr><w:tc><w:p>{DocxBuilder.Run("消える行")}</w:p></w:tc></w:tr><w:tr><w:trPr><w:ins/></w:trPr><w:tc><w:p>{DocxBuilder.Run("残る行")}</w:p></w:tc></w:tr></w:tbl>")
            .AddXml($"<w:tbl><w:tblPr/><w:tr><w:trPr>{Deleted}</w:trPr><w:tc><w:p>{DocxBuilder.Run("消える表")}</w:p></w:tc></w:tr></w:tbl>")
            .AddXml($"<w:p><w:pPr><w:rPr>{Deleted}</w:rPr></w:pPr><w:moveFrom>{DocxBuilder.Run("移動元")}</w:moveFrom></w:p>")
            .AddXml($"<w:p><w:r><w:rPr><w:b/><w:rPrChange><w:rPr/></w:rPrChange></w:rPr><w:t>最後</w:t></w:r></w:p>").Save(files, "a.docx");
        var right = new DocxBuilder().AddParagraph("別の内容").Save(files, "b.docx");
        var (document, marks, copy) = Mark(files, left, right, Side.Left);

        // 作業用コピーを読み直しても、比べたときと同じ内容になる
        CollectionAssert.AreEqual(document.Left.Items.Select(i => i.Text).ToArray(), DocxReader.Read(copy).Items.Select(i => i.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "残る増える", "前の段落と、後の段落", "残る行", "最後" }, document.Left.Items.Select(i => i.Text).ToArray());
        var names = Load(copy, "word/document.xml").Descendants().Select(e => e.Name.LocalName).ToHashSet();
        Assert.IsFalse(names.Overlaps(["ins", "del", "moveFrom", "rPrChange", "delText"]), "変更履歴の印が残らない");
        Assert.AreEqual("残る|増える|前の段落と、|後の段落|残る行|最後", string.Join("|", FindColored(copy, "word/document.xml", marks).Select(m => m.Text)));
    }

    [TestMethod]
    public void 片側にしかない差分は反対側のすぐ前に目印を付ける()
    {
        using var files = new TestFiles();
        const string Shaded = "<w:tcPr><w:shd w:val=\"clear\" w:fill=\"1F497D\"/></w:tcPr>";
        var table = $"<w:tbl><w:tblPr/><w:tr><w:tc>{Shaded}<w:p>{DocxBuilder.Run("色付きの見出し")}</w:p></w:tc></w:tr></w:tbl>";
        var left = new DocxBuilder().AddParagraph("第1段落").AddParagraph("第2段落").AddXml(table).AddParagraph("変更前").AddParagraph("最後の段落").Save(files, "a.docx");
        var right = new DocxBuilder().AddParagraph("第1段落").AddParagraph("増えた段落").AddParagraph("第2段落").AddXml(table).AddParagraph("増えた文")
            .AddParagraph("変更後").AddParagraph("増えた説明").AddParagraph("最後の段落").Save(files, "b.docx");
        var (document, marks, copy) = Mark(files, left, right, Side.Left);

        Assert.HasCount(4, document.Differences);
        Assert.AreEqual(new MarkAnchor(-1, 0), marks.Anchors[0]);
        Assert.AreEqual(new MarkAnchor(-1, 1), marks.Anchors[1], "背景色のある表は避けて、その前の段落を使う");
        Assert.AreEqual(new MarkAnchor(2, -1), marks.Anchors[3], "すぐ前も差分なら、その差分の色を使う");
        CollectionAssert.AreEqual(new[] { ("第1段落", 0), ("第2段落", 1) }, FindAnchored(copy, marks).ToArray());

        // 目印は、文字の色を変えない
        var run = Load(copy, "word/document.xml").Descendants().First(e => e.Name.LocalName == "rPr");
        CollectionAssert.AreEqual(new[] { "shd" }, run.Elements().Select(e => e.Name.LocalName).ToArray());
    }

    [TestMethod]
    public void 確認画面や外部への参照につながる設定を外す()
    {
        using var files = new TestFiles();
        const string Main = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var builder = new DocxBuilder().AddParagraph("変更前");
        builder.AddPart("settings", $"<w:settings xmlns:w=\"{Main}\"><w:updateFields w:val=\"true\"/><w:documentProtection/><w:zoom w:percent=\"100\"/></w:settings>");
        var left = builder.Save(files, "a.docx");
        using (var zip = ZipFile.Open(left, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("word/_rels/document.xml.rels")!;
            string text;
            using (var reader = new StreamReader(entry.Open())) text = reader.ReadToEnd();
            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("word/_rels/document.xml.rels").Open());
            writer.Write(text.Replace("</Relationships>", "<Relationship Id=\"x1\" Type=\"http://x/image\" Target=\"https://example.com/a.png\" TargetMode=\"External\"/>"
                + "<Relationship Id=\"x2\" Type=\"http://x/hyperlink\" Target=\"https://example.com/\" TargetMode=\"External\"/></Relationships>"));
        }

        File.Move(left, left = files.GetPath("c.docx"));
        var right = new DocxBuilder().AddParagraph("変更後").Save(files, "b.docx");
        var (_, _, copy) = Mark(files, left, right, Side.Left);

        CollectionAssert.AreEqual(new[] { "zoom" }, Load(copy, "word/settings1.xml").Root!.Elements().Select(e => e.Name.LocalName).ToArray());
        var links = Load(copy, "word/_rels/document.xml.rels").Root!.Elements().Where(e => e.Attribute("TargetMode") is not null).ToDictionary(e => e.Attribute("Id")!.Value, e => e.Attribute("Target")!.Value);
        Assert.AreEqual("NULL", links["x1"]);
        Assert.AreEqual("https://example.com/", links["x2"], "ハイパーリンクは、開いただけでは読みに行かないので残す");
    }

    [TestMethod]
    public void スライドの差分に色を付けて非表示を解除する()
    {
        using var files = new TestFiles();
        var left = new PptxBuilder().AddSlide("目的", PptxBuilder.Group("グループ", PptxBuilder.Shape("四角形", "同じ", "変更前")), PptxBuilder.Table("表", [1, 1], ["a", "b"], ["c", "d"]))
            .AddSlide("参考", null, isHidden: true, PptxBuilder.Shape("四角形", "同じ")).Save(files, "a.pptx");
        var right = new PptxBuilder().AddSlide("目的", PptxBuilder.Group("グループ", PptxBuilder.Shape("四角形", "同じ", "変更後")), PptxBuilder.Table("表", [1, 1], ["a", "b"], ["c", "e"]))
            .AddSlide("参考資料", null, isHidden: true, PptxBuilder.Shape("四角形", "同じ")).Save(files, "b.pptx");
        var (_, marks, copy) = Mark(files, left, right, Side.Left);

        CollectionAssert.AreEqual(new[] { ("変更前", 0), ("d", 1) }, FindColored(copy, "ppt/slides/slide2.xml", marks).ToArray());
        CollectionAssert.AreEqual(new[] { ("参考", 2) }, FindColored(copy, "ppt/slides/slide1.xml", marks).ToArray());
        Assert.IsNull(Load(copy, "ppt/slides/slide1.xml").Root!.Attribute("show"));
        var properties = Load(copy, "ppt/slides/slide1.xml").Descendants().First(e => e.Name.LocalName == "rPr");
        CollectionAssert.AreEqual(new[] { "solidFill", "highlight" }, properties.Elements().Select(e => e.Name.LocalName).ToArray());
        CollectionAssert.AreEqual(PptxReader.Read(left).Items.Select(i => i.Text).ToArray(), PptxReader.Read(copy).Items.Select(i => i.Text).ToArray());
    }

    private static (DocumentComparison Document, MarkResult Marks, string Copy) Mark(TestFiles files, string left, string right, Side side)
    {
        var document = (DocumentComparison)FileComparer.CompareAsync(left, right, CompareOptions.Default).GetAwaiter().GetResult();
        var kind = FileComparer.GetKind(left);
        var copy = files.GetPath("copy" + Path.GetExtension(left));
        return (document, MarkedCopy.Create(side == Side.Left ? left : right, copy, kind, MarkPlan.Create(document, side, kind == FileKind.Word), Yellow), copy);
    }

    private static XDocument Load(string path, string part)
    {
        using var zip = ZipFile.OpenRead(path);
        using var stream = zip.GetEntry(part)!.Open();
        return XDocument.Load(stream);
    }

    /// <summary>差分の色が付いた文字と、差分の番号。</summary>
    private static IEnumerable<(string Text, int Difference)> FindColored(string path, string part, MarkResult marks) =>
        FindFills(path, part).Select(f => (f.Text, marks.Colors.FindDifference(f.Color))).Where(f => f.Item2 >= 0);

    private static IEnumerable<(string Text, int Code)> FindAnchored(string path, MarkResult marks) =>
        FindFills(path, "word/document.xml").Select(f => (f.Text, marks.Colors.FindAnchorCode(f.Color))).Where(f => f.Item2 >= 0);

    private static IEnumerable<(string Text, uint Color)> FindFills(string path, string part) =>
        from run in Load(path, part).Descendants().Where(e => e.Name.LocalName == "r")
        let fill = run.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr")?.Elements().FirstOrDefault(e => e.Name.LocalName is "shd" or "highlight")
        where fill is not null
        let color = fill.Attributes().FirstOrDefault(a => a.Name.LocalName == "fill") ?? fill.Elements().First().Attribute("val")!
        select (string.Concat(run.Elements().Where(e => e.Name.LocalName == "t").Select(e => e.Value)), Convert.ToUInt32(color.Value, 16));
}
