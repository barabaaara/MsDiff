namespace MsDiff.UiTests;

/// <summary>起動時間の原因を調べるための計測。合否は判定しない。bat\measure-startup.bat で実行する。</summary>
[TestClass]
[TestCategory("Measurement")]
public sealed class StartupMeasurement : UiTest
{
    private const int Rounds = 5;

    [TestMethod]
    public void 条件を変えて起動時間を測る()
    {
        (string Name, string ExePath, bool UsesGpu)[] cases =
        [
            ("開発用のビルド", MsDiffApp.BuiltPath, true),
            ("配布用のビルド", MsDiffApp.PublishedPath, true),
            ("配布用のビルド、GPUなし", MsDiffApp.PublishedPath, false),
        ];
        var results = cases.Select(_ => new List<(int Total, IReadOnlyList<(string Name, int Time)> Details)>()).ToArray();

        // PCの状態の変化が1つの条件に偏らないように、条件を順に変えながら繰り返す。最初の1周は準備とみなして捨てる
        for (var round = 0; round <= Rounds; round++)
        {
            for (var i = 0; i < cases.Length; i++)
            {
                var folder = Files.GetPath($"case{i}");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{ "usesGpuInRemoteSession": {{(cases[i].UsesGpu ? "true" : "false")}} }""");
                using var app = new MsDiffApp(folder, [], cases[i].ExePath);
                if (round > 0) results[i].Add((app.GetTimes("起動")[^1], app.GetStartupDetails()));
            }
        }

        foreach (var (condition, times) in cases.Zip(results))
        {
            var details = times[0].Details.Select((d, i) => $"{d.Name} {Median(times.Select(t => t.Details[i].Time))}");
            Report.Write($"   {condition.Name}：{Median(times.Select(t => t.Total))} ミリ秒（{string.Join("、", times.Select(t => t.Total))}）");
            Report.Write($"      {string.Join("、", details)}");
        }

        static int Median(IEnumerable<int> values) => values.Order().ElementAt(Rounds / 2);
    }
}
