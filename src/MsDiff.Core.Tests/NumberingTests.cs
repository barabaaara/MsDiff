using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

/// <summary>Wordの自動の段落番号。</summary>
[TestClass]
public sealed class NumberingTests
{
    private static Document Read(DocxBuilder builder)
    {
        using var files = new TestFiles();
        return DocxReader.Read(builder.Save(files));
    }

    /// <summary>番号と文字を「1.:文字」の形で並べる。セルの中は「/」で区切る。</summary>
    private static string Describe(Document document) => string.Join(" ", document.Items.Where(i => i.Kind != DocItemKind.Label).Select(item =>
        string.Join("|", item.Cells.Select(cell =>
        {
            var numbers = cell.Numbers.ToDictionary(n => n.Start);
            var position = 0;
            return string.Join("/", cell.Text.Split('\n').Select(line =>
            {
                var number = numbers.TryGetValue(position, out var found) ? found.Text + ":" : "";
                position += line.Length + 1;
                return number + line;
            }));
        }))));

    private static DocxBuilder Create(string? numbering = null) => new DocxBuilder().AddNumbering(numbering ?? DocxBuilder.StandardNumbering);

    [TestMethod]
    public void 階層ごとに数え上の階層が進んだら最初に戻す()
    {
        var document = Read(Create().AddNumbered("a").AddNumbered("b", level: 1).AddNumbered("c", level: 1).AddNumbered("d", level: 2).AddNumbered("e", level: 1)
            .AddNumbered("f", level: 2).AddParagraph("番号なし").AddNumbered("g").AddNumbered("h", level: 1));
        Assert.AreEqual("1.:a 1.1:b 1.2:c (a):d 1.3:e (a):f 番号なし 2.:g 2.1:h", Describe(document));
        Assert.AreEqual("a", document.Items[0].Text, "番号は、比べる文字に含めない");
    }

    [TestMethod]
    public void 上の階層を飛ばしたときは1つ目を使ったものとして数える()
    {
        Assert.AreEqual("1.1:a 1.2:b 2.:c", Describe(Read(Create().AddNumbered("a", level: 1).AddNumbered("b", level: 1).AddNumbered("c"))));
    }

    [TestMethod]
    public void 同じ付け方の並びは続きの番号にし開始番号の指定があれば付け直す()
    {
        var numbering = DocxBuilder.StandardNumbering + "<w:num w:numId=\"2\"><w:abstractNumId w:val=\"0\"/></w:num>"
            + "<w:num w:numId=\"3\"><w:abstractNumId w:val=\"0\"/><w:lvlOverride w:ilvl=\"0\"><w:startOverride w:val=\"1\"/></w:lvlOverride></w:num>";
        Assert.AreEqual("1.:a 2.:b 3.:c 1.:d 2.:e",
            Describe(Read(Create(numbering).AddNumbered("a").AddNumbered("b").AddNumbered("c", 2).AddNumbered("d", 3).AddNumbered("e", 3))));
    }

    [TestMethod]
    public void 番号を付け直さない指定と数字にそろえる指定に従う()
    {
        const string numbering = """
            <w:abstractNum w:abstractNumId="0">
            <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="japaneseCounting"/><w:lvlText w:val="第%1章"/></w:lvl>
            <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:lvlRestart w:val="0"/><w:lvlText w:val="第%2条"/></w:lvl>
            <w:lvl w:ilvl="2"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:isLgl/><w:lvlText w:val="%1-%2-%3"/></w:lvl>
            </w:abstractNum><w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num>
            """;
        Assert.AreEqual("第一章:a 第1条:b 第2条:c 第二章:d 第3条:e 2-3-1:f",
            Describe(Read(Create(numbering).AddNumbered("a").AddNumbered("b", level: 1).AddNumbered("c", level: 1).AddNumbered("d").AddNumbered("e", level: 1).AddNumbered("f", level: 2))));
    }

    [TestMethod]
    public void スタイルに決められた番号を使い段落の指定で消せる()
    {
        const string numbering = """
            <w:abstractNum w:abstractNumId="0">
            <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:pStyle w:val="chapter"/><w:lvlText w:val="%1"/></w:lvl>
            <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="decimal"/><w:pStyle w:val="section"/><w:lvlText w:val="%1.%2"/></w:lvl>
            </w:abstractNum><w:num w:numId="5"><w:abstractNumId w:val="0"/></w:num>
            """;
        const string styles = """
            <w:style w:type="paragraph" w:styleId="chapter"><w:name w:val="章"/><w:basedOn w:val="1"/><w:pPr><w:numPr><w:numId w:val="5"/></w:numPr></w:pPr></w:style>
            <w:style w:type="paragraph" w:styleId="section"><w:name w:val="節"/><w:basedOn w:val="2"/><w:pPr><w:numPr><w:numId w:val="5"/></w:numPr></w:pPr></w:style>
            <w:style w:type="paragraph" w:styleId="special"><w:name w:val="特別な節"/><w:basedOn w:val="section"/></w:style>
            """;
        var document = Read(new DocxBuilder { ExtraStyles = styles }.AddNumbering(numbering).AddParagraph("a", "chapter").AddParagraph("b", "section")
            .AddXml($"<w:p><w:pPr><w:pStyle w:val=\"section\"/><w:numPr><w:numId w:val=\"0\"/></w:numPr></w:pPr>{DocxBuilder.Run("c")}</w:p>")
            .AddParagraph("d", "special").AddParagraph("e", "chapter"));
        Assert.AreEqual("1:a 1.1:b c 1.2:d 2:e", Describe(document));
        CollectionAssert.AreEqual(new[] { 1, 2, 2, 2, 1 }, document.Items.Select(i => i.HeadingLevel).ToArray());
    }

    [TestMethod]
    [DataRow("decimalZero", 5, "05")]
    [DataRow("upperRoman", 49, "XLIX")]
    [DataRow("lowerRoman", 4, "iv")]
    [DataRow("lowerLetter", 28, "bb")]
    [DataRow("decimalFullWidth", 12, "１２")]
    [DataRow("decimalEnclosedCircle", 20, "⑳")]
    [DataRow("decimalEnclosedCircle", 21, "21")]
    [DataRow("decimalEnclosedParen", 3, "⑶")]
    [DataRow("aiueoFullWidth", 10, "コ")]
    [DataRow("irohaFullWidth", 3, "ハ")]
    [DataRow("ideographTraditional", 2, "乙")]
    [DataRow("japaneseCounting", 120, "百二十")]
    [DataRow("japaneseDigitalTenThousand", 10, "一〇")]
    [DataRow("japaneseLegal", 3, "参")]
    [DataRow("numberInDash", 7, "- 7 -")]
    [DataRow("none", 1, "")]
    [DataRow("知らない種類", 6, "6")]
    public void 番号の種類ごとの文字にする(string format, int start, string expected)
    {
        var document = Read(Create($"<w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"{start}\"/><w:numFmt w:val=\"{format}\"/><w:lvlText w:val=\"[%1]\"/></w:lvl>"
            + "</w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>").AddNumbered("a"));
        Assert.AreEqual($"[{expected}]", document.Items[0].Cells[0].Numbers[0].Text);
    }

    [TestMethod]
    public void 桁数を決めた番号と箇条書きの記号を読む()
    {
        const string numbering = """
            <w:abstractNum w:abstractNumId="0">
            <w:lvl w:ilvl="0"><w:start w:val="1"/><mc:AlternateContent><mc:Choice Requires="w14"><w:numFmt w:val="custom" w:format="001, 002, 003, ..."/></mc:Choice><mc:Fallback><w:numFmt w:val="decimal"/></mc:Fallback></mc:AlternateContent><w:lvlText w:val="%1"/></w:lvl>
            <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="bullet"/><w:lvlText w:val="&#xF06C;"/><w:rPr><w:rFonts w:ascii="Wingdings" w:hAnsi="Wingdings"/></w:rPr></w:lvl>
            <w:lvl w:ilvl="2"><w:start w:val="1"/><w:numFmt w:val="bullet"/><w:lvlText w:val="・"/></w:lvl>
            <w:lvl w:ilvl="3"><w:start w:val="1"/><w:numFmt w:val="bullet"/><w:lvlText w:val="u"/><w:rPr><w:rFonts w:hAnsi="Wingdings"/></w:rPr></w:lvl>
            </w:abstractNum><w:num w:numId="1"><w:abstractNumId w:val="0"/></w:num>
            """;
        Assert.AreEqual("001:a ●:b ・:c ◆:d",
            Describe(Read(Create(numbering).AddNumbered("a").AddNumbered("b", level: 1).AddNumbered("c", level: 2).AddNumbered("d", level: 3))));
    }

    [TestMethod]
    public void 表のセルの中では段落ごとに番号を付ける()
    {
        static string Row(params string[] cells) => $"<w:tr>{string.Concat(cells.Select(c => $"<w:tc>{c}</w:tc>"))}</w:tr>";
        static string Plain(string text) => $"<w:p>{DocxBuilder.Run(text)}</w:p>";
        var document = Read(Create().AddXml("<w:tbl>"
            + Row(DocxBuilder.CreateNumbered(""), Plain("処理日"))
            + Row(DocxBuilder.CreateNumbered(""), Plain("手順") + DocxBuilder.CreateNumbered("読む", level: 1) + DocxBuilder.CreateNumbered("書く", level: 1) + Plain("以上"))
            + "</w:tbl>"));
        Assert.AreEqual("1.:|処理日 2.:|手順/2.1:読む/2.2:書く/以上", Describe(document));
    }

    [TestMethod]
    public void 削除された段落と行は数えず図形の中は別に数える()
    {
        const string deletedMark = "<w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr><w:rPr><w:del w:id=\"1\"/></w:rPr></w:pPr>";
        var document = Read(Create().AddNumbered("a").AddXml($"<w:p>{deletedMark}<w:del><w:r><w:delText>消した段落</w:delText></w:r></w:del></w:p>").AddNumbered("b")
            .AddXml($"<w:tbl><w:tr><w:trPr><w:del w:id=\"2\"/></w:trPr><w:tc>{DocxBuilder.CreateNumbered("消した行")}</w:tc></w:tr></w:tbl>").AddNumbered("c")
            .AddXml($"<w:p><w:r><w:pict><w:txbxContent>{DocxBuilder.CreateNumbered("図形")}</w:txbxContent></w:pict></w:r></w:p>").AddNumbered("d"));
        Assert.AreEqual("1.:a 2.:b 3.:c  1.:図形 4.:d", Describe(document));
    }

    [TestMethod]
    public void 番号の付け方が壊れていても比べられる()
    {
        Assert.AreEqual("a", Describe(Read(Create("<w:abstractNum").AddNumbered("a"))));
        Assert.AreEqual("a", Describe(Read(Create("").AddNumbered("a"))), "番号の並びがない");
    }

    [TestMethod]
    public void 番号のずれは差分にしない()
    {
        var result = DocumentComparer.Compare(Read(Create().AddNumbered("概要").AddNumbered("処理")), Read(Create().AddNumbered("概要").AddNumbered("前提").AddNumbered("処理")), CompareOptions.Default);
        Assert.AreEqual(ChangeKind.Added, result.Differences.Single().Kind);
        Assert.AreEqual("2.", result.GetItem(Side.Left, 2)!.Cells[0].Numbers[0].Text);
        Assert.AreEqual("3.", result.GetItem(Side.Right, 2)!.Cells[0].Numbers[0].Text);
    }
}
