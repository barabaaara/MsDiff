using MsDiff.Core.Diff;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class TextDifferTests
{
    /// <summary>違う部分を角かっこで囲んで返す。</summary>
    private static string Mark(string text, IReadOnlyList<TextRange> ranges)
    {
        foreach (var range in ranges.Reverse()) text = text.Insert(range.End, "]").Insert(range.Start, "[");
        return text;
    }

    private static (string Left, string Right) Compare(string left, string right, CompareOptions? options = null)
    {
        var result = new TextDiffer(options ?? CompareOptions.Default).Compare(left, right);
        return (Mark(left, result.Left), Mark(right, result.Right));
    }

    [TestMethod]
    [DataRow("結果をログに出力する。", "結果を照合結果テーブルに登録する。", "結果を[ログに出力]する。", "結果を[照合結果テーブルに登録]する。")]
    [DataRow("取込件数を表示する。", "取込件数とエラー件数を表示する。", "取込件数を表示する。", "取込件数[とエラー件数]を表示する。")]
    [DataRow("期限は2026年です", "期限は2027年です", "期限は[2026]年です", "期限は[2027]年です")]
    [DataRow("user_name", "user_id", "user_[name]", "user_[id]")]
    [DataRow("", "追加", "", "[追加]")]
    [DataRow("同じ", "同じ", "同じ", "同じ")]
    [DataRow("𠮷野家", "吉野家", "[𠮷]野家", "[吉]野家")]
    public void 違う文字の範囲を求める(string left, string right, string expectedLeft, string expectedRight)
    {
        var (actualLeft, actualRight) = Compare(left, right);
        Assert.AreEqual(expectedLeft, actualLeft);
        Assert.AreEqual(expectedRight, actualRight);
    }

    [TestMethod]
    public void 無視する設定の違いには印を付けない()
    {
        var options = new CompareOptions(IgnoreWhitespace: true, IgnoreCase: true, IgnoreWidth: true);
        Assert.AreEqual(("ABC 1\n2 [旧]", "ａｂｃ1 ２[新]"), Compare("ABC 1\n2 旧", "ａｂｃ1 ２新", options));
    }

    [TestMethod]
    public void とても長い文字列は前後の同じ部分を除いた全体を示す()
    {
        var body = string.Concat(Enumerable.Range(0, 3000).Select(i => (char)('あ' + i % 80)));
        var left = "前" + body + "旧" + body + "旧" + body + body + "後";
        var right = "前" + body + "新" + body + "新" + body + body + "後";
        var result = new TextDiffer(CompareOptions.Default).Compare(left, right);
        Assert.AreEqual(new TextRange(1 + body.Length, body.Length + 2), result.Left.Single());
        Assert.AreEqual(new TextRange(1 + body.Length, body.Length + 2), result.Right.Single());
    }
}
