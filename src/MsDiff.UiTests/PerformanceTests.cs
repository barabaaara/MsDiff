using System.Diagnostics;
using MsDiff.App.Rendering;

namespace MsDiff.UiTests;

/// <summary>
/// 要件定義書の性能の目標（N-01からN-05、N-07、N-08、N-17、N-18）。本体の記録に残る時間をもとにする。
/// 起動直後の比較を3回測り、真ん中の値で判定する。利用者が使う、配布用のビルドだけを判定する。
/// </summary>
[TestClass]
public sealed class PerformanceTests : UiTest
{
    private const int Repeat = 3;

    [TestMethod]
    public void 起動は2秒以内()
    {
        var times = new List<int>();
        for (var i = 0; i < Repeat; i++)
        {
            Open();
            times.Add(App.GetTimes("起動")[^1]);
        }

        Report.Write($"   最後の起動の内訳：{string.Join("、", App.GetStartupDetails().Select(d => $"{d.Name} {d.Time}"))}");
        Judge("N-01 起動", times, 2000, "ミリ秒");
    }

    /// <summary>
    /// 起動を速くするため、最初はGPUを使わずに表示している。その後でGPUに切り替わらないと、スクロールが滑らかにならない。
    /// GPUを使わない設定のときと比べて、GPUのための部品が増えているかで判定する。
    /// </summary>
    [TestMethod]
    public void 表示した後にGPUでの描画に切り替わる()
    {
        if (!System.Windows.SystemParameters.IsRemoteSession) Assert.Inconclusive("GPUを使わない設定が効くのはリモートデスクトップだけなので、ここでは比べられません。");
        var files = TestData.CreateSample(Files);
        var added = GetModules(usesGpu: true).Except(GetModules(usesGpu: false), StringComparer.OrdinalIgnoreCase).Order().ToArray();
        Report.Write($"   GPUに切り替わって増えた部品：{(added.Length == 0 ? "なし" : string.Join("、", added))}");
        if (added.Length == 0) Assert.Inconclusive("部品の違いがなく、GPUに切り替わったかを判定できませんでした。");

        IEnumerable<string> GetModules(bool usesGpu)
        {
            var folder = Files.GetPath(usesGpu ? "gpu" : "software");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "settings.json"), $$"""{ "usesGpuInRemoteSession": {{(usesGpu ? "true" : "false")}} }""");
            using var app = new MsDiffApp(folder, [files.Left, files.Right]);
            app.WaitForFirstResult();
            WaitForColor(app.Window);

            // 切り替えは表示の後に裏で行われるので、十分に待つ。その間に、表示が消える瞬間がないかも調べる
            var (total, missing) = (0, 0);
            for (var watch = Stopwatch.StartNew(); watch.ElapsedMilliseconds < 3000; total++)
            {
                if (!HasColor(app.Window)) missing++;
            }

            Report.Write($"   GPUを{(usesGpu ? "使う" : "使わない")}設定で、結果を出した後の3秒間に表示が消えていた回数：{missing}（{total}回撮影）");
            return app.GetModuleNames();
        }
    }

    [TestMethod]
    public void 比較2000行は1秒以内() => Judge("N-02 比較から表示まで（2,000行×20列）", Measure(TestData.CreateTable(Files, 2000)), 1000, "ミリ秒");

    [TestMethod]
    public void 比較50000行は3秒以内でメモリは500MB以内()
    {
        var memories = new List<int>();
        Judge("N-03 比較から表示まで（50,000行×20列）", Measure(TestData.GetLargeFiles(), () => memories.Add((int)App.MemoryInMegabytes)), 3000, "ミリ秒");
        Judge("N-07 表示中のメモリ（50,000行×20列）", memories, 500, "MB");
    }

    [TestMethod]
    public void Wordの比較100ページは2秒以内() => Judge("N-04 比較から表示まで（Word、100ページ）", Measure(TestData.CreateLongDocuments(Files)), 2000, "ミリ秒");

    [TestMethod]
    public void PowerPointの比較100スライドは2秒以内() => Judge("N-05 比較から表示まで（PowerPoint、100スライド）", Measure(TestData.CreateLongSlides(Files)), 2000, "ミリ秒");

    [TestMethod]
    [DataRow("長い文書", ".docx", "Word、約70ページ")]
    [DataRow("長い資料", ".pptx", "PowerPoint、100スライド")]
    public void 互換モードの実物表示は5秒以内(string name, string extension, string size)
    {
        WriteSettings(("wordView", "Full"), ("powerPointView", "Full"), ("fullViewMode", "Compatible"));
        Judge($"N-17 互換モードの準備から表示まで（{size}）", MeasureFullView(TestData.CopySamples(Files, name, extension), Repeat), 5000, "ミリ秒");
    }

    [TestMethod]
    [DataRow("長い文書", ".docx", "Word、約70ページ")]
    [DataRow("長い資料", ".pptx", "PowerPoint、100スライド")]
    public void Officeモードの実物表示は30秒以内(string name, string extension, string size)
    {
        FullViewTests.RequireOffice(extension);
        WriteSettings(("wordView", "Full"), ("powerPointView", "Full"), ("fullViewMode", "Office"));
        var times = MeasureFullView(TestData.CopySamples(Files, name, extension), 1); // 時間がかかるので、1回だけ測る
        Assert.IsFalse(Window.IsVisible("ModeNote"), $"互換モードになった：{Window.GetText("ModeNote")}");
        Judge($"N-18 Officeモードの準備から表示まで（{size}）", times, 30_000, "ミリ秒");
    }

    private List<int> MeasureFullView((string Left, string Right) files, int count)
    {
        var times = new List<int>();
        for (var i = 0; i < count; i++)
        {
            OpenAndCompare(files);
            App.WaitForPages(seconds: 200);
            times.Add(App.GetTimes("実物表示の準備")[^1]);
        }

        Report.Write($"   {App.ReadLog().Last(l => l.Contains(" 実物表示の準備 "))[24..]}");
        return times;
    }

    /// <summary>実物表示の部品を読み込むと、起動とメモリに影響する（N-08）。</summary>
    [TestMethod]
    public void 簡易表示では実物表示の部品を読み込まない()
    {
        OpenAndCompare(TestData.CreateDocuments(Files));
        var modules = App.GetModuleNames();
        foreach (var name in new[] { "pdfium.dll", "WebView2Loader.dll", "Microsoft.Web.WebView2.Core.dll" }) Assert.DoesNotContain(name, modules);
    }

    private List<int> Measure((string Left, string Right) files, Action? onShown = null)
    {
        var times = new List<int>();
        for (var i = 0; i < Repeat; i++)
        {
            OpenAndCompare(files);

            // 記録の時間は、本体が表示の処理を終えるまで。実際に画面に出るまでの時間も加える
            var watch = Stopwatch.StartNew();
            WaitForColor(Window);
            times.Add(App.GetTimes("比較から表示まで")[^1] + (int)watch.ElapsedMilliseconds);
            onShown?.Invoke();
        }

        return times;
    }

    private static void WaitForColor(UiWindow window) => Wait.Until("差分の色が画面に出ている", () => HasColor(window));

    private static bool HasColor(UiWindow window) => window.Capture().Count(DifferenceColors.Default, window.Bounds) > 0;

    private static void Judge(string title, List<int> values, int limit, string unit)
    {
        var median = values.Order().ElementAt(values.Count / 2);
        Report.Write($"   {title}：{median} {unit}（測った値 {string.Join("、", values)}。目標 {limit} {unit}以内）");
        if (!MsDiffApp.IsPublished) Assert.Inconclusive("性能は、配布用のビルドで判定します。bat\\test-ui.bat で実行してください。");
        Assert.IsLessThanOrEqualTo(limit, median, title);
    }
}
