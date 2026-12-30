using System.Diagnostics;

namespace MsDiff.App.Services;

/// <summary>起動にかかった時間と、その内訳を記録する。遅くなったときに、原因の場所を調べるために使う。</summary>
public static class StartupLog
{
    private static readonly List<(string Name, DateTime End)> Steps = [];

    /// <summary>1つ前の区切りからここまでの処理に、名前を付ける。</summary>
    public static void Mark(string name) => Steps.Add((name, DateTime.UtcNow));

    /// <summary>プロセスの開始から、最後の区切りまでの時間を書く。</summary>
    public static void Write()
    {
        using var process = Process.GetCurrentProcess();
        var start = process.StartTime.ToUniversalTime();
        var previous = start;
        var details = new List<string>();
        foreach (var (name, end) in Steps)
        {
            details.Add($"{name} {(end - previous).TotalMilliseconds:F0}");
            previous = end;
        }

        Log.Time("起動", previous - start, string.Join("、", details));
    }
}
