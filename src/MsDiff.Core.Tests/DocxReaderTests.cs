using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class DocxReaderTests
{
    private static Document Read(DocxBuilder builder)
    {
        using var files = new TestFiles();
        return DocxReader.Read(builder.Save(files));
    }

    /// <summary>項目を「種類:文字」の形にする。</summary>
    private static string[] Describe(Document document) => [.. document.Items.Select(i => $"{(i.IsInShape ? "図形内" : "")}{i.Kind switch
    {
        DocItemKind.TableRow => "行",
        DocItemKind.Label => "区切り",
        _ => i.HeadingLevel > 0 ? $"見出し{i.HeadingLevel}" : "段落",
    }}:{string.Join('|', i.Cells.Select(c => c.Text))}")];

    [TestMethod]
    public void 段落と表を上から順に並べる()
    {
        var document = Read(new DocxBuilder().AddParagraph("1. 概要", "1").AddParagraph("本文です。").AddParagraph("")
            .AddTable(["No", "項目"], ["1", "処理日"]).AddParagraph("章の題", "custom"));
        CollectionAssert.AreEqual(new[] { "見出し1:1. 概要", "段落:本文です。", "段落:", "行:No|項目", "行:1|処理日", "見出し2:章の題" }, Describe(document));
    }

    [TestMethod]
    public void タブと改行と記号を文字として読む()
    {
        var document = Read(new DocxBuilder().AddParagraph("項目\t値\n次の行").AddXml(
            "<w:p><w:r><w:t>A</w:t><w:noBreakHyphen/><w:t>B</w:t><w:br w:type=\"page\"/><w:sym w:font=\"Wingdings\" w:char=\"25A0\"/><w:t> 空白 </w:t></w:r></w:p>"));
        CollectionAssert.AreEqual(new[] { "段落:項目\t値\n次の行", "段落:A-B■ 空白 " }, Describe(document));
    }

    [TestMethod]
    public void 自動の項目は保存されている表示結果を使いふりがなは除く()
    {
        var document = Read(new DocxBuilder().AddXml("<w:p><w:r><w:t>全</w:t></w:r><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> NUMPAGES </w:instrText></w:r>"
            + "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>12</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r><w:r><w:t>ページ</w:t></w:r></w:p>"
            + "<w:p><w:r><w:ruby><w:rubyPr/><w:rt><w:r><w:t>しょうごう</w:t></w:r></w:rt><w:rubyBase><w:r><w:t>照合</w:t></w:r></w:rubyBase></w:ruby></w:r></w:p>"
            + "<w:p><w:hyperlink><w:r><w:t>リンク</w:t></w:r></w:hyperlink><w:sdt><w:sdtPr><w:t>設定</w:t></w:sdtPr><w:sdtContent><w:r><w:t>入力欄</w:t></w:r></w:sdtContent></w:sdt></w:p>"));
        CollectionAssert.AreEqual(new[] { "段落:全12ページ", "段落:照合", "段落:リンク入力欄" }, Describe(document));
    }

    [TestMethod]
    public void 図形の文字は段落の後に置き古い書き方と二重に数えない()
    {
        var document = Read(new DocxBuilder().AddShape("図の前の文", "開始", "終了").AddShape("文字のない図形", "").AddParagraph("次の段落"));
        CollectionAssert.AreEqual(new[] { "段落:図の前の文", "図形内区切り:［図形］", "図形内段落:開始", "図形内段落:終了", "段落:文字のない図形", "段落:次の段落" }, Describe(document));

        // 段落の番号は、図形の中も数え、古い書き方の中は数えない
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 5 },
            document.Items.Where(i => i.Kind == DocItemKind.Paragraph).Select(i => i.Cells[0].Source.First).ToArray());
    }

    [TestMethod]
    public void 変更履歴はすべて承諾した状態で読む()
    {
        const string deletedMark = "<w:pPr><w:rPr><w:del w:id=\"1\"/></w:rPr></w:pPr>";
        var document = Read(new DocxBuilder()
            .AddXml("<w:p><w:r><w:t>結果を</w:t></w:r><w:del><w:r><w:delText>ログに出力</w:delText></w:r></w:del><w:ins><w:r><w:t>表に登録</w:t></w:r></w:ins><w:r><w:t>する。</w:t></w:r></w:p>")
            .AddXml("<w:p><w:moveFrom><w:r><w:t>移動前</w:t></w:r></w:moveFrom><w:moveTo><w:r><w:t>移動後</w:t></w:r></w:moveTo></w:p>")
            .AddXml($"<w:p>{deletedMark}<w:del><w:r><w:delText>消した段落</w:delText></w:r></w:del></w:p>")
            .AddXml($"<w:p>{deletedMark}<w:r><w:t>前半と</w:t></w:r></w:p><w:p><w:pPr><w:pPrChange><w:pPr><w:pStyle w:val=\"1\"/></w:pPr></w:pPrChange></w:pPr><w:r><w:t>後半</w:t></w:r></w:p>")
            .AddXml("<w:tbl><w:tr><w:trPr><w:del w:id=\"2\"/></w:trPr><w:tc><w:p><w:r><w:t>消した行</w:t></w:r></w:p></w:tc></w:tr>"
                + "<w:tr><w:trPr><w:ins w:id=\"3\"/></w:trPr><w:tc><w:p><w:r><w:t>足した行</w:t></w:r></w:p></w:tc><w:tc><w:tcPr><w:cellDel w:id=\"4\"/></w:tcPr><w:p><w:r><w:t>消したセル</w:t></w:r></w:p></w:tc></w:tr></w:tbl>"));
        CollectionAssert.AreEqual(new[] { "段落:結果を表に登録する。", "段落:移動後", "段落:前半と後半", "行:足した行" }, Describe(document));
    }

    [TestMethod]
    public void 表の幅と結合と入れ子を読む()
    {
        var inner = DocxBuilder.CreateTable(null, [["内1", "内2"]]);
        var document = Read(new DocxBuilder().AddTable([1000, 3000, 1000], [["No", "説明", "備考"]])
            .AddXml("<w:tbl><w:tblGrid><w:gridCol w:w=\"1000\"/><w:gridCol w:w=\"3000\"/></w:tblGrid><w:tr>"
                + $"<w:tc><w:tcPr><w:gridSpan w:val=\"2\"/></w:tcPr><w:p><w:r><w:t>外</w:t></w:r></w:p>{inner}<w:p/></w:tc></w:tr></w:tbl>")
            .AddTable(["左", "右"]));
        CollectionAssert.AreEqual(new[] { "行:No|説明|備考", "行:外\n内1\n内2\n", "行:左|右" }, Describe(document));
        CollectionAssert.AreEqual(new[] { 0.2, 0.6, 0.2, 1, 0.5, 0.5 }, document.Items.SelectMany(i => i.Cells).Select(c => c.Width).ToArray());
    }

    [TestMethod]
    public void 本文の後にヘッダーとフッターと脚注を並べる()
    {
        var document = Read(new DocxBuilder().AddParagraph("本文").AddFooter("フッターの文字").AddHeader("ヘッダーの文字").AddHeader("使わない先頭ページ用", "first").AddHeader("使わない偶数ページ用", "even")
            .AddFootnotes("注の1つ目", "注の2つ目"));
        CollectionAssert.AreEqual(new[] { "段落:本文", "区切り:ヘッダー", "段落:ヘッダーの文字", "区切り:フッター", "段落:フッターの文字", "区切り:脚注", "段落:注の1つ目", "段落:注の2つ目" }, Describe(document));

        var first = Read(new DocxBuilder().AddParagraph("本文").AddHeader("表紙用", "first").AddSectionXml("<w:titlePg/>").AddHeader("", "default"));
        CollectionAssert.AreEqual(new[] { "段落:本文", "区切り:ヘッダー（先頭ページ）", "段落:表紙用" }, Describe(first), "文字のないヘッダーは出さない");
    }

    [TestMethod]
    public void 画像の数と読めない部分を注意書きに入れる()
    {
        var builder = new DocxBuilder().AddXml("<w:p><w:r><w:drawing><a:blip xmlns:a=\"urn:a\"/></w:drawing></w:r></w:p><w:p><w:r><w:drawing><c:chart xmlns:c=\"urn:c\"/></w:drawing></w:r></w:p>");
        builder.AddPart("footnotes", "<壊れている");
        CollectionAssert.AreEquivalent(new[] { new ReadNote(NoteKind.Picture, "", 2), new ReadNote(NoteKind.UnreadablePart, "脚注") }, Read(builder).Notes.ToArray());
    }

    [TestMethod]
    public void 壊れた本文は壊れていると分かる()
    {
        using var files = new TestFiles();
        var path = new DocxBuilder().AddXml("<w:p>").Save(files);
        Assert.AreEqual(CompareError.Corrupted, Assert.ThrowsExactly<CompareException>(() => DocxReader.Read(path)).Error);
    }
}
