using MsDiff.Core.Diff;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class SequenceAlignerTests
{
    private static int[] Align(string left, string right) =>
        SequenceAligner.Align([.. left.Select(c => (ulong)c)], [.. right.Select(c => (ulong)c)]).RightOfLeft;

    [TestMethod]
    [DataRow("", "")]
    [DataRow("abc", "")]
    [DataRow("", "abc")]
    [DataRow("abc", "abc")]
    [DataRow("abc", "xyz")]
    public void 端の場合でも正しい長さの結果を返す(string left, string right)
    {
        var result = Align(left, right);
        Assert.HasCount(left.Length, result);
        Assert.AreEqual(left == right ? left.Length : 0, result.Count(i => i >= 0));
    }

    [TestMethod]
    public void 途中に追加された要素を飛ばして対応付ける() => CollectionAssert.AreEqual(new[] { 0, 1, 3, 4 }, Align("abcd", "abXcd"));

    [TestMethod]
    public void 途中で削除された要素は対応なしにする() => CollectionAssert.AreEqual(new[] { 0, -1, 1, 2 }, Align("abcd", "acd"));

    [TestMethod]
    public void 総当たりで求めた最大の対応数と一致する()
    {
        var random = new Random(1);
        for (var n = 0; n < 3000; n++)
        {
            var left = Create(random.Next(0, 14));
            var right = Create(random.Next(0, 14));
            var result = SequenceAligner.Align(left, right).RightOfLeft;

            var last = -1;
            for (var i = 0; i < result.Length; i++)
            {
                if (result[i] < 0) continue;
                Assert.IsGreaterThan(last, result[i], "順番が入れ替わっている");
                Assert.AreEqual(left[i], right[result[i]]);
                last = result[i];
            }

            Assert.AreEqual(LongestCommonLength(left, right), result.Count(i => i >= 0), $"{string.Join(",", left)} / {string.Join(",", right)}");
        }

        ulong[] Create(int length) => [.. Enumerable.Range(0, length).Select(_ => (ulong)random.Next(1, 5))];
    }

    [TestMethod]
    public void 計算量の上限に達したら打ち切ったことを知らせる()
    {
        var random = new Random(2);
        ulong[] Create() => [.. Enumerable.Range(0, 20_000).Select(_ => (ulong)random.Next(0, 5000))];
        var result = SequenceAligner.Align(Create(), Create(), stepLimit: 100_000);
        Assert.IsTrue(result.IsApproximate);
    }

    [TestMethod]
    public void 中止の合図で止まる()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => SequenceAligner.Align([1, 2, 3], [3, 1, 2], cancel.Token));
    }

    private static int LongestCommonLength(ulong[] left, ulong[] right)
    {
        var table = new int[left.Length + 1, right.Length + 1];
        for (var i = left.Length - 1; i >= 0; i--)
        {
            for (var j = right.Length - 1; j >= 0; j--)
                table[i, j] = left[i] == right[j] ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);
        }

        return table[0, 0];
    }
}
