using System.Windows.Automation;

namespace MsDiff.UiTests.Support;

/// <summary>画面が期待した状態になるまで待つ。決まった時間を待つより速く、遅いPCでも失敗しにくい。</summary>
internal static class Wait
{
    public const double DefaultSeconds = 10;

    /// <param name="description">待っている状態。間に合わなかったときのメッセージに使う。</param>
    public static void Until(string description, Func<bool> condition, double seconds = DefaultSeconds) =>
        For(description, () => condition() ? "" : null, seconds);

    /// <summary>値が期待どおりになるまで待つ。間に合わなければ、最後の値を示して失敗にする。</summary>
    public static void UntilEqual<T>(T expected, Func<T> get, string description, double seconds = DefaultSeconds)
    {
        T? last = default;
        Until($"{description}が <{expected}>", () => EqualityComparer<T>.Default.Equals(expected, last = get()), seconds, () => $"実際は <{last}>");
    }

    /// <summary>値を得られるまで待つ。</summary>
    public static T For<T>(string description, Func<T?> get, double seconds = DefaultSeconds) where T : class
    {
        T? result = null;
        Until(description, () => (result = get()) is not null, seconds, () => "");
        return result!;
    }

    private static void Until(string description, Func<bool> condition, double seconds, Func<string> describeLast)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            try
            {
                if (condition()) return;
            }
            catch (ElementNotAvailableException)
            {
                // 画面を作り直している途中なので、もう一度探す
            }

            if (DateTime.UtcNow > end) throw new AssertFailedException($"{seconds:F0}秒待っても、次の状態になりませんでした：{description}　{describeLast()}");
            Thread.Sleep(30);
        }
    }
}
