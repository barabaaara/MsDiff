using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class DocumentComparerTests
{
    private static DocumentComparison Compare(DocxBuilder left, DocxBuilder right, CompareOptions? options = null)
    {
        using var files = new TestFiles();
        return DocumentComparer.Compare(DocxReader.Read(left.Save(files, "l.docx")), DocxReader.Read(right.Save(files, "r.docx")), options ?? CompareOptions.Default);
    }

    private static DocxBuilder Paragraphs(params string[] texts)
    {
        var builder = new DocxBuilder();
        foreach (var text in texts) builder.AddParagraph(text);
        return builder;
    }

    /// <summary>並びを「左の番号-右の番号」の形にする。変更には印を付ける。</summary>
    private static string Describe(DocumentComparison result) =>
        string.Join(' ', result.Rows.Select(r => $"{(r.Left < 0 ? "" : r.Left)}-{(r.Right < 0 ? "" : r.Right)}{(r.Kind == ChangeKind.Modified ? "*" : "")}"));

    [TestMethod]
    public void 段落の追加と削除があっても対応する段落を揃える()
    {
        var result = Compare(
            Paragraphs("1. 概要", "夜間バッチは件数を照合し、結果をログに出力する。", "照合の対象は、当日に取り込んだデータとする。", "この段落は不要になった。", "以上"),
            Paragraphs("1. 概要", "夜間バッチは件数を照合し、結果を照合結果テーブルに登録する。", "件数が一致しない場合は、担当者に通知する。", "照合の対象は、当日に取り込んだデータとする。", "以上"));
        Assert.AreEqual("0-0 1-1* -2 2-3 3- 4-4", Describe(result));
        CollectionAssert.AreEqual(new[] { ChangeKind.Modified, ChangeKind.Added, ChangeKind.Deleted }, result.Differences.Select(d => d.Kind).ToArray());
        Assert.AreEqual(3, result.DifferenceCount);
    }

    [TestMethod]
    public void 似ていない段落は変更ではなく削除と追加にする()
    {
        var result = Compare(Paragraphs("最初", "この画面では、取り込んだデータの一覧を表示する。", "最後"), Paragraphs("最初", "不要になったログは、月末にまとめて削除する。", "最後"));
        Assert.AreEqual("0-0 1- -1 2-2", Describe(result));
    }

    [TestMethod]
    public void 短い語句は1文字だけの違いでも変更とみなす()
    {
        var result = Compare(Paragraphs("設計書", "第1版", "以上"), Paragraphs("設計書", "第2版", "以上"));
        Assert.AreEqual("0-0 1-1* 2-2", Describe(result));
    }

    [TestMethod]
    public void 表は行を揃えて違うセルを示す()
    {
        var result = Compare(new DocxBuilder().AddTable(["No", "項目", "必須"], ["1", "処理日", "○"], ["2", "取込元", "－"], ["3", "備考", "－"]),
            new DocxBuilder().AddTable(["No", "項目", "必須"], ["1", "処理日", "○"], ["2", "取込元", "○"], ["3", "再実行の区分", "－"], ["4", "備考", "－"]));
        Assert.AreEqual(ChangeKind.Modified, result.Rows[2].Kind);
        CollectionAssert.AreEqual(new[] { 2 }, result.MatchCells(2)!.GetChanged(Side.Right));
        CollectionAssert.AreEqual(new[] { ChangeKind.Modified, ChangeKind.Added, ChangeKind.Modified }, result.Differences.Select(d => d.Kind).ToArray());
        CollectionAssert.AreEqual(new[] { 0 }, result.MatchCells(4)!.GetChanged(Side.Left), "番号だけが変わった行");
    }

    [TestMethod]
    public void 表に列が増えても残りのセルを揃える()
    {
        var result = Compare(new DocxBuilder().AddTable(["No", "項目名", "説明"], ["1", "処理日", "取込を行った日"]),
            new DocxBuilder().AddTable(["No", "項目名", "型", "説明"], ["1", "処理日", "日付", "取込を行った日"]));
        foreach (var row in new[] { 0, 1 })
        {
            Assert.IsEmpty(result.MatchCells(row)!.GetChanged(Side.Left));
            CollectionAssert.AreEqual(new[] { 2 }, result.MatchCells(row)!.GetChanged(Side.Right));
            Assert.AreEqual(2, result.MatchCells(row)!.GetPartner(Side.Right, 3), "右の「説明」は、左の3つ目のセルに対応する");
        }
    }

    [TestMethod]
    public void 図形とヘッダーと脚注の違いも見つける()
    {
        var result = Compare(new DocxBuilder().AddShape("本文", "照合エラー時は再実行画面へ").AddHeader("設計書 第1版").AddFootnotes("注の説明"),
            new DocxBuilder().AddShape("本文", "照合エラー時は一覧画面へ").AddHeader("設計書 第2版").AddFootnotes("注の説明"));
        CollectionAssert.AreEqual(new[] { "照合エラー時は一覧画面へ", "設計書 第2版" }, result.Differences.Select(d => result.GetItem(Side.Right, d.StartRow)!.Text).ToArray());
        Assert.IsTrue(result.Differences.All(d => d.Kind == ChangeKind.Modified));
    }

    [TestMethod]
    public void 空白を無視する設定では空の段落の増減を数えない()
    {
        var (left, right) = (Paragraphs("1つ目 の段落", "2つ目"), Paragraphs("1つ目の段落", "", "2つ目", ""));
        Assert.AreEqual(3, Compare(left, right).DifferenceCount);
        var result = Compare(left, right, new CompareOptions(IgnoreWhitespace: true));
        Assert.AreEqual(0, result.DifferenceCount);
        Assert.HasCount(4, result.Rows, "表示には残す");
    }

    [TestMethod]
    public void 全部の段落が少しずつ違っても追加した段落を見つける()
    {
        string[] Create(string word, bool adds) => [.. Enumerable.Range(1, 400).SelectMany(i => adds && i == 200
            ? new[] { "途中に追加したまったく新しい段落。", $"手順{i}：対象{i * 37 % 101}のデータを{word}する。" }
            : [$"手順{i}：対象{i * 37 % 101}のデータを{word}する。"])];
        var result = Compare(Paragraphs(Create("登録", false)), Paragraphs(Create("更新", true)));
        Assert.AreEqual(1, result.Differences.Count(d => d.Kind == ChangeKind.Added));
        Assert.AreEqual(400, result.Differences.Count(d => d.Kind == ChangeKind.Modified));
        Assert.HasCount(401, result.Differences);
    }

    [TestMethod]
    public async Task ファイルの種類に合わせて比べ左右の種類が違えば知らせる()
    {
        using var files = new TestFiles();
        var (left, right) = (Paragraphs("古い文").Save(files, "l.docx"), Paragraphs("新しい文").Save(files, "r.docm"));
        Assert.IsInstanceOfType<DocumentComparison>(await FileComparer.CompareAsync(left, right, CompareOptions.Default));
        var book = new XlsxBuilder().AddSheet("表", ["値"]).Save(files);
        Assert.AreEqual(CompareError.KindMismatch, (await Assert.ThrowsExactlyAsync<CompareException>(() => FileComparer.CompareAsync(left, book, CompareOptions.Default))).Error);
    }

    [TestMethod]
    public void 壊れた文字があっても比べられる()
    {
        static Document Create(string text) => new([new DocItem(DocItemKind.Paragraph, [new DocCell(text, 1, default)])], []);
        var result = DocumentComparer.Compare(Create("壊れた文字\uD842"), Create("壊れた文字"), new CompareOptions(true, true, true));
        Assert.AreEqual(1, result.DifferenceCount);
    }
}
