using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;
using static MsDiff.Core.Tests.PptxBuilder;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class PresentationComparerTests
{
    private static DocumentComparison Compare(PptxBuilder left, PptxBuilder right, CompareOptions? options = null)
    {
        using var files = new TestFiles();
        return PresentationComparer.Compare(PptxReader.Read(left.Save(files, "l.pptx")), PptxReader.Read(right.Save(files, "r.pptx")), options ?? CompareOptions.Default);
    }

    /// <summary>差分を「変更:左→右」の形で並べる。</summary>
    private static string[] Describe(DocumentComparison result) => [.. result.Differences.Select(d => d.Kind switch
    {
        ChangeKind.Modified => $"変更:{result.GetItem(Side.Left, d.StartRow)!.Text}→{result.GetItem(Side.Right, d.StartRow)!.Text}",
        ChangeKind.Added => $"追加{d.RowCount}:{result.GetItem(Side.Right, d.StartRow)!.Text}",
        _ => $"削除{d.RowCount}:{result.GetItem(Side.Left, d.StartRow)!.Text}",
    })];

    private static string DescribeSlides(DocumentComparison result) =>
        string.Join(" ", result.Slides.Select(s => $"{s.Left?.Number}-{s.Right?.Number}{(s.Kind == ChangeKind.Modified ? "*" : "")}"));

    [TestMethod]
    public void スライドの追加と削除があっても対応するスライドを揃える()
    {
        var left = new PptxBuilder().AddSlide("表紙", Shape("a", "第1版")).AddSlide("処理の流れ", Shape("b", "夜間に1回、取込処理を実行する。")).AddSlide("古い資料", Shape("c", "使わなくなった説明。")).AddSlide("まとめ", Shape("d", "以上"));
        var right = new PptxBuilder().AddSlide("表紙", Shape("a", "第1版")).AddSlide("前提", Shape("e", "新しく加えた前提の説明。"), Shape("f", "補足")).AddSlide("処理の流れ", Shape("b", "1時間ごとに、取込処理を実行する。")).AddSlide("まとめ", Shape("d", "以上"));
        var result = Compare(left, right);
        Assert.AreEqual("1-1 -2 2-3* 3- 4-4", DescribeSlides(result));
        CollectionAssert.AreEqual(new[] { "追加5:前提", "変更:夜間に1回、取込処理を実行する。→1時間ごとに、取込処理を実行する。", "削除3:古い資料" }, Describe(result), "スライドは、中の図形も含めて1件と数える");
        foreach (var slide in result.Slides) Assert.AreEqual(DocItemKind.Slide, (result.GetItem(Side.Left, slide.FirstRow) ?? result.GetItem(Side.Right, slide.FirstRow))!.Kind);
        Assert.AreEqual(result.Rows.Length, result.Slides.Sum(s => s.RowCount));
    }

    [TestMethod]
    public void 続けて足した2枚のスライドは2件と数える()
    {
        var left = new PptxBuilder().AddSlide("表紙");
        var result = Compare(left, new PptxBuilder().AddSlide("表紙").AddSlide("一つ目").AddSlide("二つ目"));
        CollectionAssert.AreEqual(new[] { "追加1:一つ目", "追加1:二つ目" }, Describe(result));
    }

    [TestMethod]
    public void タイトルが同じなら中身が大きく変わっても同じスライドとみなしタイトルの変更も示す()
    {
        var left = new PptxBuilder().AddSlide("表紙").AddSlide("体制", Shape("a", "総務部が受け付ける。")).AddSlide("画面の例", Shape("b", "一覧画面で状況を確かめ、必要なら取り消す。"));
        var right = new PptxBuilder().AddSlide("表紙").AddSlide("体制", Shape("c", "窓口を3つに分ける。")).AddSlide("画面の見本", Shape("b", "一覧画面で状況を確かめ、必要なら取り消す。"));
        var result = Compare(left, right);
        Assert.AreEqual("1-1 2-2* 3-3*", DescribeSlides(result));
        CollectionAssert.AreEqual(new[] { "削除2:［a］", "追加2:［c］", "変更:画面の例→画面の見本" }, Describe(result));
    }

    [TestMethod]
    public void 図形の順番や名前だけの違いは差分にしない()
    {
        var left = new PptxBuilder().AddSlide("a", Shape("四角形 1", "取込"), Shape("四角形 2", "照合"), Shape("四角形 3", "登録"));
        Assert.AreEqual(0, Compare(left, new PptxBuilder().AddSlide("a", Shape("四角形 3", "登録"), Shape("四角形 1", "取込"), Shape("四角形 2", "照合"))).DifferenceCount, "重なりの順番");
        Assert.AreEqual(0, Compare(left, new PptxBuilder().AddSlide("a", Shape("Box 7", "取込"), Shape("Box 8", "照合"), Shape("Box 9", "登録"))).DifferenceCount, "名前");
    }

    [TestMethod]
    public void 同じ名前の図形は文字がまったく違っても変更とみなす()
    {
        var result = Compare(new PptxBuilder().AddSlide("a", Shape("四角形 1", "件数"), Shape("四角形 2", "担当", "田中", "確認の後に登録する。")),
            new PptxBuilder().AddSlide("a", Shape("四角形 1", "変更後の文言"), Shape("四角形 2", "担当", "佐藤", "確認の後に登録する。"), Shape("四角形 3", "追加した図形")));
        CollectionAssert.AreEqual(new[] { "変更:件数→変更後の文言", "変更:田中→佐藤", "追加2:［四角形 3］" }, Describe(result));
        CollectionAssert.AreEqual(new[] { 0 }, result.MatchCells(result.Differences[0].StartRow)!.GetChanged(Side.Left));
    }

    [TestMethod]
    public void 削除した図形は元の場所の近くに出す()
    {
        var result = Compare(new PptxBuilder().AddSlide("a", Shape("1", "取込"), Shape("2", "不要になった説明"), Shape("3", "登録")), new PptxBuilder().AddSlide("a", Shape("1", "取込"), Shape("3", "登録")));
        CollectionAssert.AreEqual(new[] { "a", "［1］", "取込", "［2］", "不要になった説明", "［3］", "登録" },
            Enumerable.Range(0, result.Rows.Length).Select(r => result.GetItem(Side.Left, r)!.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "削除2:［2］" }, Describe(result));
    }

    [TestMethod]
    public void 表とノートとグループの中の違いも見つける()
    {
        PptxBuilder Create(string owner, string note, string label) => new PptxBuilder().AddSlide("a", note, false,
            Table("表 7", [1, 1], ["工程", "担当"], ["取込", "システム"], ["確認", owner]), Group("グループ 5", Shape("四角形 2", label)));
        var result = Compare(Create("担当者", "説明を補足する。", "照合へ"), Create("責任者", "説明を短くする。", "登録へ"));
        CollectionAssert.AreEqual(new[] { "変更:確認\t担当者→確認\t責任者", "変更:照合へ→登録へ", "変更:説明を補足する。→説明を短くする。" }, Describe(result));
        CollectionAssert.AreEqual(new[] { 1 }, result.MatchCells(result.Differences[0].StartRow)!.GetChanged(Side.Right));
    }

    [TestMethod]
    public void 番号のずれと非表示の違いは差分にしない()
    {
        var result = Compare(new PptxBuilder().AddSlide("a").AddSlide("b"), new PptxBuilder().AddSlide("新しい").AddSlide("a").AddSlide("b", null, true));
        Assert.AreEqual("-1 1-2 2-3", DescribeSlides(result));
        Assert.AreEqual(1, result.DifferenceCount);
    }

    [TestMethod]
    public void どのスライドにもある文字は似ているかの判断に使わない()
    {
        const string footer = "備品予約システムの説明資料 社外には出さないこと";
        PptxBuilder Create(params string[] texts) => texts.Aggregate(new PptxBuilder(), (b, t) => b.AddSlide(null, Shape("本文", t), Shape("フッター", footer)));
        var result = Compare(Create("一枚目の説明", "二つ目の話", "廃止した機能", "三番の図", "最後の章"), Create("一枚目の説明", "二つ目の話", "新規の画面", "三番の図", "最後の章"));
        Assert.AreEqual("1-1 2-2 3- -3 4-4 5-5", DescribeSlides(result));
    }

    [TestMethod]
    public void 空白の違いを無視できる()
    {
        PptxBuilder Create(string text) => new PptxBuilder().AddSlide("a", Shape("四角形 1", text));
        Assert.AreEqual(1, Compare(Create("取込 処理"), Create("取込処理")).DifferenceCount);
        Assert.AreEqual(0, Compare(Create("取込 処理"), Create("取込処理"), new CompareOptions(true, false, false)).DifferenceCount);
    }
}
