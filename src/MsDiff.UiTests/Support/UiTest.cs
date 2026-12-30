using System.Diagnostics;
using MsDiff.Core.Tests;

[assembly: DoNotParallelize] // マウスとキーボードは1つしかないので、1件ずつ実行する

namespace MsDiff.UiTests.Support;

/// <summary>画面のテストの共通部分。テストごとに、新しい設定でMsDiffを起動する。</summary>
public abstract class UiTest
{
    /// <summary>毎回同じ大きさで始めて、結果が前回の設定に左右されないようにする。</summary>
    private const string WindowSettings = """ "window": { "left": 20, "top": 20, "width": 1100, "height": 660, "isMaximized": false } """;

    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private MsDiffApp? _app;

    public TestContext TestContext { get; set; } = null!;

    private protected TestFiles Files { get; } = new();

    private protected MsDiffApp App => _app ?? throw new InvalidOperationException("先にOpenを呼んでください。");

    private protected UiWindow Window => App.Window;

    private string DataFolder => Files.GetPath("data");

    [TestInitialize]
    public void Initialize()
    {
        NativeMethods.UsePhysicalPixels();
        if (!NativeMethods.IsDesktopAvailable()) Assert.Inconclusive("画面がロックされているか、リモートデスクトップが切断されているため、実行できません。");
        Directory.CreateDirectory(DataFolder);
        WriteSettings();
    }

    /// <summary>次に起動するときの設定を書く。</summary>
    /// <param name="settings">ウィンドウの位置のほかに加える、設定の項目。</param>
    private protected void WriteSettings(params (string Name, string Value)[] settings) => File.WriteAllText(Path.Combine(DataFolder, "settings.json"),
        $"{{ {string.Join(", ", settings.Select(s => $"\"{s.Name}\": \"{s.Value}\"").Append(WindowSettings))} }}");

    /// <summary>MsDiffを起動する。起動中なら、閉じてから起動し直す。設定は同じテストの中で引き継ぐ。</summary>
    private protected void Open(params string[] files)
    {
        Close();
        _app = new MsDiffApp(DataFolder, files);
    }

    private protected void Close()
    {
        _app?.Dispose();
        _app = null;
    }

    /// <summary>2つのファイルを指定して起動し、結果が表示されるまで待つ。</summary>
    private protected void OpenAndCompare((string Left, string Right) files)
    {
        Open(files.Left, files.Right);
        App.WaitForFirstResult();
    }

    [TestCleanup]
    public void Cleanup()
    {
        const int maxLength = 80;
        var name = $"{GetType().Name}_{TestContext.TestDisplayName ?? TestContext.TestName}";
        foreach (var letter in Path.GetInvalidFileNameChars()) name = name.Replace(letter, '_');
        if (name.Length > maxLength) name = name[..maxLength];
        var outcome = TestContext.CurrentTestOutcome;
        var isPassed = outcome == UnitTestOutcome.Passed;
        Report.Write($"{(isPassed ? "OK" : outcome == UnitTestOutcome.Inconclusive ? "--" : "NG")} {_watch.Elapsed.TotalSeconds,5:F1}秒 {name}");
        if (!isPassed && TestContext.TestException is { } error) Report.Write($"{error}\n");

        try
        {
            _app?.SaveImages(Path.Combine(Report.Folder, (isPassed ? "" : "NG_") + name));
            if (!isPassed && _app is not null) Report.Write($"MsDiffの記録：\n{string.Join("\n", _app.ReadLog().TakeLast(30))}\n");
        }
        finally
        {
            _app?.Dispose();
            Files.Dispose();
        }
    }
}

[TestClass]
public sealed class TestSetup
{
    [AssemblyInitialize]
    public static void Start(TestContext context)
    {
        if (!File.Exists(MsDiffApp.ExePath)) throw new FileNotFoundException($"MsDiff.exeがありません。先に本体をビルドしてください。\n{MsDiffApp.ExePath}");
        Report.Start();
    }

    [AssemblyCleanup]
    public static void End() => TestData.DeleteLargeFiles();
}
