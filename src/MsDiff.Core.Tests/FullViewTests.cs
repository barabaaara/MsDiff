using System.Runtime.InteropServices;
using MsDiff.App.FullView;
using MsDiff.App.Pdf;
using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.Core.Diff;
using MsDiff.Core.Marking;
using MsDiff.Core.Model;

namespace MsDiff.Core.Tests;

/// <summary>実物表示のうち、WPFとOfficeを使わない部分のテスト。</summary>
[TestClass]
public sealed class FullViewTests
{
    private const uint Yellow = 0xFFD800;

    // ---- PDF ----

    [TestMethod]
    public async Task PDFの大きさと塗りつぶしを読む()
    {
        using var files = new TestFiles();
        var path = new PdfBuilder().AddPage(200, 100, PdfBuilder.Fill(0xFFD83C, 20, 10, 50, 12, 100), PdfBuilder.Fill(0xFDFEFF, 20, 30, 50, 12, 100)).AddPage(100, 200).Save(files, "日本語の名前.pdf");
        await PdfThread.RunAsync(() =>
        {
            using var pdf = new PdfDocument(path);
            CollectionAssert.AreEqual(new[] { new PageSize(200, 100), new PageSize(100, 200) }, pdf.Pages.ToArray());
            var fills = pdf.FindFills(0);
            CollectionAssert.AreEqual(new[] { 0xFFD83Cu, 0xFDFEFFu }, fills.Select(f => f.Color).ToArray(), "わずかな色の違いも、PDFを通して読み取れる");
            Assert.AreEqual(20, fills[0].Box.X, 0.01);
            Assert.AreEqual(10, fills[0].Box.Y, 0.01, "位置は、ページの左上から数える");
            Assert.AreEqual(12, fills[0].Box.Height, 0.01);
            Assert.IsEmpty(pdf.FindFills(1));
            return true;
        });
    }

    [TestMethod]
    public async Task ページを画像にする()
    {
        using var files = new TestFiles();
        var path = new PdfBuilder().AddPage(200, 100, PdfBuilder.Fill(0x0000FF, 100, 0, 100, 50, 100)).Save(files);
        await PdfThread.RunAsync(() =>
        {
            // 紙の左上の150×80だけを使っているとして、2倍の大きさで描く
            using var pdf = new PdfDocument(path, [new PageSize(150, 80)]);
            Assert.AreEqual(new PageSize(150, 80), pdf.Pages[0]);
            const int Width = 300, Height = 160, Stride = Width * 4;
            var buffer = Marshal.AllocHGlobal(Stride * Height);
            try
            {
                pdf.Render(0, 2, buffer, Width, Height, Stride);
                int GetPixel(int x, int y) => Marshal.ReadInt32(buffer, y * Stride + x * 4) & 0xFFFFFF;
                Assert.AreEqual(0xFFFFFF, GetPixel(190, 20));
                Assert.AreEqual(0x0000FF, GetPixel(210, 20));
                Assert.AreEqual(0x0000FF, GetPixel(299, 90));
                Assert.AreEqual(0xFFFFFF, GetPixel(299, 110));
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return true;
        });
    }

    [TestMethod]
    public async Task 壊れたPDFとページ数の違いはエラーにする()
    {
        using var files = new TestFiles();
        var broken = files.GetPath("broken.pdf");
        await File.WriteAllTextAsync(broken, "PDFではない");
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => PdfThread.RunAsync(() => new PdfDocument(broken)));
        var path = new PdfBuilder().AddPage(100, 100).Save(files);
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => PdfThread.RunAsync(() => new PdfDocument(path, [new PageSize(10, 10), new PageSize(10, 10)])));
    }

    // ---- 差分の位置 ----

    [TestMethod]
    public void 塗りつぶしの色から差分の位置を求める()
    {
        var colors = new MarkColors(Yellow, 3, new HashSet<uint>());
        var anchors = new Dictionary<int, MarkAnchor> { [1] = new(-1, 0), [2] = new(0, -1) };
        FilledBox[] first = [new(colors.GetColor(0), new Box(50, 100, 200, 14)), new(colors.GetColor(0), new Box(50, 114, 80, 14)), new(0x123456, new Box(0, 0, 10, 10))];
        FilledBox[] second = [new(colors.GetColor(0), new Box(50, 30, 90, 14)), new(colors.GetAnchorColor(0), new Box(50, 60, 90, 14)), new(colors.GetAnchorColor(0), new Box(50, 74, 20, 14))];
        PageSize[] pages = [new(595, 842), new(595, 842)];
        var side = MarkFinder.Find(pages, [first, second], new MarkResult(colors, anchors), 3, _ => false);

        var mark = side.Marks[0]!;
        CollectionAssert.AreEqual(new[] { new PageBox(0, new Box(50, 100, 200, 28)), new PageBox(1, new Box(50, 30, 90, 14)) }, mark.Boxes.ToArray(), "続いた行は1つにまとめる");
        Assert.AreEqual(new PagePoint(0, 100), mark.Start);
        Assert.AreEqual(new PagePoint(1, 44), mark.End);
        Assert.IsNull(side.Marks[1]);
        Assert.AreEqual(new PagePoint(1, 88), side.Anchors[1], "目印を付けた段落の下端");
        Assert.AreEqual(new PagePoint(1, 44), side.Anchors[2], "すぐ前の差分の下端");
    }

    [TestMethod]
    public void 目印がいくつか見つからなくても残りの位置はずれない()
    {
        var colors = new MarkColors(Yellow, 60, new HashSet<uint>());
        var anchors = Enumerable.Range(0, 60).ToDictionary(i => i, i => new MarkAnchor(-1, i));
        var fills = Enumerable.Range(0, 60).Where(i => i is not (5 or 6 or 40)).Select(i => new FilledBox(colors.GetAnchorColor(i), new Box(50, i * 10, 50, 8))).ToList();
        fills.Insert(20, new FilledBox(colors.GetAnchorColor(3), new Box(300, fills[20].Box.Y - 1, 5, 5))); // たまたま同じ色の図形
        var side = MarkFinder.Find([new PageSize(595, 842)], [fills], new MarkResult(colors, anchors), 60, _ => false);
        for (var i = 0; i < 60; i++)
        {
            if (i is 5 or 6 or 40) Assert.IsNull(side.Anchors[i], $"{i}番");
            else Assert.AreEqual(new PagePoint(0, i * 10 + 8), side.Anchors[i], $"{i}番");
        }
    }

    // ---- 配置 ----

    [TestMethod]
    public void Wordは同じ番号のページを並べて幅に合わせる()
    {
        var pages = CreateWord(leftPages: 2, rightPages: 3);
        CollectionAssert.AreEqual(new[] { new PageRow(0, 0), new PageRow(1, 1), new PageRow(-1, 2) }, pages.Rows);

        var layout = new PageLayout(pages, 324, 324, 1, 1);
        Assert.AreEqual(0.5, layout.Scale, 0.001, "余白を除いた幅に、ページがちょうど収まる");
        Assert.AreEqual(new Box(12, 12, 300, 400), layout.GetPageBox(Side.Left, 0));
        Assert.AreEqual(new Box(12, 424, 300, 400), layout.GetPageBox(Side.Right, 1));
        Assert.AreEqual(0, layout.ContentWidth, "横にはスクロールしない");
        Assert.AreEqual(12 + 412 * 3, layout.ContentHeight);
        Assert.AreEqual(1, layout.FindRow(430));

        Assert.AreEqual(96.0 / 72, new PageLayout(pages, 2000, 2000, 1, 1).Scale, 0.001, "実際の紙より大きくはしない");
        Assert.AreEqual(624, new PageLayout(pages, 324, 324, 2, 1).ContentWidth, "拡大すると、横にもスクロールする");
    }

    [TestMethod]
    public void 片側にしかない差分は目印の位置に合わせて薄い印を付ける()
    {
        var pages = CreateWord(leftPages: 2, rightPages: 3);
        Assert.AreEqual(new PagePoint(0, 300), pages.GetPosition(Side.Left, 1), "目印の位置");
        Assert.AreEqual(new PagePoint(1, 40), pages.GetPosition(Side.Right, 1));
        Assert.IsTrue(pages.IsShown(1));
        Assert.IsFalse(pages.IsShown(2));
        Assert.IsNull(pages.GetPosition(Side.Left, 2));

        var layout = new PageLayout(pages, 324, 324, 1, 1);
        var (left, right) = (layout.CreateMarks(Side.Left), layout.CreateMarks(Side.Right));
        CollectionAssert.AreEqual(new[] { true, false }, left.Select(m => m.IsStrong).ToArray());
        Assert.AreEqual(12 + 100 * 0.5, left[0].Start);
        Assert.AreEqual(12 + 300 * 0.5, left[1].Start);
        Assert.AreEqual(424 + 40 * 0.5, right[1].Start);
        Assert.AreEqual(10 * 0.5, right[1].Length);
    }

    [TestMethod]
    public void 簡易表示の行とページの高さを差分の位置から対応付ける()
    {
        var pages = CreateWord(leftPages: 2, rightPages: 3);
        var layout = new PageLayout(pages, 324, 324, 1, 1);
        Assert.AreEqual(0, layout.EstimateY(0));
        Assert.AreEqual(62, layout.EstimateY(1), "差分のある行は、その位置");
        Assert.AreEqual(162, layout.EstimateY(3));
        Assert.AreEqual(112, layout.EstimateY(2), "差分の間は、等間隔とみなす");
        foreach (var row in new[] { 0, 1, 2, 3 }) Assert.AreEqual(row, layout.EstimateRow(layout.EstimateY(row) + 0.01));
    }

    [TestMethod]
    public void PowerPointは対応するスライドを並べる()
    {
        using var files = new TestFiles();
        var left = new PptxBuilder().AddSlide("目的", PptxBuilder.Shape("四角形", "夜間に実行する処理")).AddSlide("手順", null, false, PptxBuilder.Shape("四角形", "取り込みと照合")).Save(files, "a.pptx");
        var right = new PptxBuilder().AddSlide("目的", PptxBuilder.Shape("四角形", "夜間に実行する処理")).AddSlide("追加した説明", PptxBuilder.Shape("四角形", "再実行のしかた"))
            .AddSlide("手順", "ノートを追加", false, PptxBuilder.Shape("四角形", "取り込みと照合")).Save(files, "b.pptx");
        var document = (DocumentComparison)FileComparer.CompareAsync(left, right, CompareOptions.Default).GetAwaiter().GetResult();
        Assert.HasCount(2, document.Differences);

        PageSide Create(int count) => new([.. Enumerable.Repeat(new PageSize(960, 540), count)], new MarkLocation?[2], new PagePoint?[2]);
        var pages = new PageComparison(document, Create(2), Create(3));
        CollectionAssert.AreEqual(new[] { new PageRow(0, 0), new PageRow(-1, 1), new PageRow(1, 2) }, pages.Rows);
        Assert.IsNull(pages.GetPosition(Side.Left, 0), "左にはないスライド");
        Assert.AreEqual(new PagePoint(1, 0), pages.GetPosition(Side.Right, 0));
        Assert.AreEqual(new PagePoint(1, 0), pages.GetPosition(Side.Left, 1), "ノートの差分では、スライドの先頭へ移動する");
        Assert.IsFalse(pages.IsShown(1));

        var layout = new PageLayout(pages, 504, 504, 1, 1);
        Assert.AreEqual(layout.GetPageBox(Side.Left, 1).Y, layout.GetPageBox(Side.Right, 2).Y, "対応するスライドは同じ高さに並ぶ");
    }

    [TestMethod]
    public void 見えているページと現在の差分の枠を描く()
    {
        var pages = CreateWord(leftPages: 2, rightPages: 3);
        var layout = new PageLayout(pages, 324, 324, 1, 1);
        var painter = new PagePainter(pages, layout, 1);
        var pane = new Box(0, 0, 324, 300);
        CollectionAssert.AreEqual(new[] { 0 }, painter.FindPages(Side.Left, pane, 0, 0).Select(p => p.Page).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 1 }, painter.FindPages(Side.Left, pane, 0, 200).Select(p => p.Page).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 1 }, painter.FindPages(Side.Left, pane, 0, 0, extra: 300).Select(p => p.Page).ToArray(), "次のページも、先に用意する");
        Assert.IsEmpty(painter.FindPages(Side.Left, pane, 0, 850).ToArray(), "左にないページ");

        var surface = new DrawRecorder();
        var drawn = new List<(int, Box)>();
        painter.Draw(surface, Side.Left, pane, 0, 40, 0, (page, box) => drawn.Add((page, box)));
        CollectionAssert.AreEqual(new[] { (0, new Box(12, -28, 300, 400)) }, drawn);
        Assert.HasCount(4, surface.Fills.Where(f => f.Color == Theme.Current), "枠の4本の線");

        Assert.AreEqual(0, painter.HitTest(Side.Left, 12 + 60 * 0.5, 12 + 105 * 0.5));
        Assert.AreEqual(-1, painter.HitTest(Side.Left, 12 + 60 * 0.5, 12 + 130 * 0.5));
    }

    /// <summary>3つの差分のある文書。1つ目は変更、2つ目は右だけにある段落、3つ目は表示に出ていない差分。</summary>
    private static PageComparison CreateWord(int leftPages, int rightPages)
    {
        DocItem Paragraph(string text) => new(DocItemKind.Paragraph, [new DocCell(text, 1, new SourceRange("word/document.xml", 0, 1))]);
        var left = new Document([.. new[] { "同じ1", "変更前の文章", "同じ2", "同じ3", "画像の説明の前" }.Select(Paragraph)], []);
        var right = new Document([.. new[] { "同じ1", "変更後の文章", "同じ2", "増えた段落", "同じ3", "画像の説明の後" }.Select(Paragraph)], []);
        var document = DocumentComparer.Compare(left, right, CompareOptions.Default);
        Assert.HasCount(3, document.Differences);

        PageSize[] CreatePages(int count) => [.. Enumerable.Repeat(new PageSize(600, 800), count)];
        MarkLocation Mark(int page, double y) => new([new PageBox(page, new Box(50, y, 100, 10))], new PagePoint(page, y), new PagePoint(page, y + 10));
        return new PageComparison(document, new PageSide(CreatePages(leftPages), [Mark(0, 100), null, null], [null, new PagePoint(0, 300), null]),
            new PageSide(CreatePages(rightPages), [Mark(0, 120), Mark(1, 40), null], [null, null, null]));
    }

    // ---- 一時ファイルと知らせ ----

    [TestMethod]
    public void 作業用のフォルダは終了するときに消す()
    {
        var first = WorkFolder.Create();
        var second = WorkFolder.Create();
        File.WriteAllText(Path.Combine(first, "a.txt"), "a");
        Assert.AreEqual(Path.GetDirectoryName(first), Path.GetDirectoryName(second), "起動ごとに、1つのフォルダにまとめる");
        WorkFolder.DeleteOld();
        Assert.IsTrue(File.Exists(Path.Combine(first, "a.txt")), "使っている間は消さない");
        WorkFolder.Delete(second);
        Assert.IsFalse(Directory.Exists(second));
        WorkFolder.Close();
        Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(first)));
    }

    [TestMethod]
    public void 前回残った作業用のフォルダを消す()
    {
        var old = Path.Combine(DataFolder.Work, "残ったもの");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "left.docx"), "");
        Directory.SetCreationTimeUtc(old, DateTime.UtcNow.AddHours(-1));
        if (Directory.GetCreationTimeUtc(old) > DateTime.UtcNow.AddMinutes(-1)) return; // 作成日時を変えられない環境では確かめられない
        WorkFolder.DeleteOld();
        Assert.IsFalse(Directory.Exists(old));
    }

    [TestMethod]
    public void 互換モードにした理由を示す()
    {
        Assert.AreEqual("互換モードで表示しています。見た目がOfficeと違う場合があります。", FullViewMessages.GetCompatible("Word", null));
        Assert.AreEqual("WordがこのPCに入っていないため、互換モードで表示しています。見た目がOfficeと違う場合があります。", FullViewMessages.GetCompatible("Word", FullViewError.OfficeNotInstalled));
        Assert.AreEqual("実物表示にできないため、簡易表示で続けます。PowerPointで変換できなかった。互換モードに必要な部品（WebView2）がこのPCに入っていない。",
            FullViewMessages.GetFailed("PowerPoint", FullViewError.BrowserNotInstalled, FullViewError.OfficeFailed));
    }
}
