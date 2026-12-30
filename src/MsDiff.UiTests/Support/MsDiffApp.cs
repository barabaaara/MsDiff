using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using MsDiff.App.Services;

namespace MsDiff.UiTests.Support;

/// <summary>起動したMsDiff。設定と記録は、利用者のものとは別のフォルダに保存させる。</summary>
internal sealed partial class MsDiffApp : IDisposable
{
    private readonly Process _process;
    private readonly string _dataFolder;

    /// <summary>起動する前に、記録に残っていた比較の回数。</summary>
    private readonly int _previousResults;

    /// <param name="exePath">起動するMsDiff.exe。省略すると、テストの対象のビルド。</param>
    public MsDiffApp(string dataFolder, IEnumerable<string> files, string? exePath = null)
    {
        _dataFolder = dataFolder;
        var start = new ProcessStartInfo(exePath ?? ExePath) { UseShellExecute = false };
        start.Environment[DataFolder.VariableName] = dataFolder;
        foreach (var file in files) start.ArgumentList.Add(file);
        var startCount = GetTimes("起動").Count;
        _previousResults = GetTimes("比較から表示まで").Count;
        _process = Process.Start(start)!;

        // 画面の部品を調べると起動が遅くなるので、起動が終わるまでは記録だけを見る
        Wait.Until("起動が終わっている", () => _process.HasExited || GetTimes("起動").Count > startCount, seconds: 30);
        Window = Wait.For("MsDiffのウィンドウが出ている", () => FindWindow(t => t.Contains("MsDiff")));
    }

    /// <summary>配布用のビルドをテストしているか。バッチが環境変数で指定する。</summary>
    public static bool IsPublished { get; } = Environment.GetEnvironmentVariable("MSDIFF_TEST_PUBLISHED") == "1";

    public static string ExePath => IsPublished ? PublishedPath : BuiltPath;

    /// <summary>開発用のビルド（bin\Release）。</summary>
    public static string BuiltPath => GetMetadata("AppPath");

    /// <summary>配布用のビルド（publish\MsDiff）。</summary>
    public static string PublishedPath => GetMetadata("PublishedAppPath");

    public UiWindow Window { get; }

    /// <summary>MsDiffが使っているメモリ（MB）。</summary>
    public long MemoryInMegabytes
    {
        get
        {
            _process.Refresh();
            return _process.WorkingSet64 >> 20;
        }
    }

    /// <summary>MsDiffが読み込んでいる部品（DLL）の名前。</summary>
    public IReadOnlyCollection<string> GetModuleNames()
    {
        _process.Refresh();
        return _process.Modules.Cast<ProcessModule>().Select(m => m.ModuleName).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static string GetMetadata(string key) =>
        Path.GetFullPath(typeof(MsDiffApp).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!);

    // ---- 比較 ----

    /// <summary>比較を始める操作をして、結果が表示されるまで待つ。</summary>
    public void Compare(Action start)
    {
        var count = GetTimes("比較から表示まで").Count;
        var message = Window.GetText("Message");
        start();
        WaitForResult(count, message);
    }

    /// <summary>起動時に指定した2つのファイルの、比較結果が表示されるまで待つ。</summary>
    public void WaitForFirstResult() => WaitForResult(_previousResults, "");

    private void WaitForResult(int previousCount, string previousMessage) => Wait.Until("比較結果が表示されている", () =>
    {
        if (GetTimes("比較から表示まで").Count > previousCount) return true;
        var message = Window.GetText("Message");
        return message != previousMessage && message.Contains("ません") ? throw new AssertFailedException($"比較できませんでした：{message}") : false;
    }, seconds: 60);

    /// <summary>記録に残っている、処理にかかった時間（ミリ秒）。古いものから順に返す。</summary>
    public IReadOnlyList<int> GetTimes(string action) => [.. ReadLog()
        .Select(line => TimeLine().Match(line))
        .Where(m => m.Success && m.Groups["action"].Value == action)
        .Select(m => int.Parse(m.Groups["time"].Value, CultureInfo.InvariantCulture))];

    /// <summary>最後の起動にかかった時間の内訳（ミリ秒）。</summary>
    public IReadOnlyList<(string Name, int Time)> GetStartupDetails() => [.. ReadLog().Last(l => l.Contains(" 起動 ")).Split(" ms ", 2)[1]
        .Split('、').Select(part => part.Trim().Split(' ')).Select(p => (p[0], int.Parse(p[1], CultureInfo.InvariantCulture)))];

    public string[] ReadLog()
    {
        var path = Path.Combine(_dataFolder, "logs", "msdiff.log");
        if (!File.Exists(path)) return [];
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); // 本体の書き込みを妨げない
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    [GeneratedRegex(@"^\S+ \S+ (?<action>\S+) (?<time>\d+) ms")]
    private static partial Regex TimeLine();

    // ---- 比較の内容 ----

    /// <summary>表示中のビューの名前。Excelの表、WordとPowerPointの簡易表示（Document）、実物表示（Pages）のどれか。</summary>
    public string ViewName => new[] { "Document", "Pages" }.FirstOrDefault(Window.IsVisible) ?? "Table";

    /// <summary>実物表示に切り替わり、見えているページを描き終わるまで待つ。</summary>
    public void WaitForPages(double seconds = 60)
    {
        Wait.Until("実物表示に切り替わっている", () =>
        {
            if (Window.IsVisible("Pages")) return true;
            var note = Window.IsVisible("ModeNote") ? Window.GetText("ModeNote") : "";
            return note.Contains("できない") ? throw new AssertFailedException($"実物表示にできませんでした：{note}") : false;
        }, seconds);
        Wait.Until("ページを描き終わっている", () => !Window.GetStatus("Pages").Contains("描画中"));
    }

    /// <summary>一時ファイルの置き場所にあるフォルダ。</summary>
    public string[] GetWorkFolders() => Directory.Exists(WorkPath) ? Directory.GetDirectories(WorkPath) : [];

    private string WorkPath => Path.Combine(_dataFolder, "work");

    /// <summary>左右それぞれの内容が見えている範囲。スクロールバーは含まない。</summary>
    public Rect GetPane(bool isLeft)
    {
        var bar = Window.GetBounds(isLeft ? "LeftVerticalBar" : "RightVerticalBar"); // 縦の位置と高さは、横にあるスクロールバーと同じ
        var splitter = Window.GetBounds("PaneSplitter");
        var isStacked = splitter.Width > splitter.Height;
        var left = isLeft || isStacked ? Window.GetBounds(ViewName).Left : splitter.Right;
        return new Rect(left, bar.Top, bar.Left - left, bar.Height);
    }

    /// <summary>スクロールの位置。0から100で、スクロールできない向きは-1。</summary>
    public (double X, double Y) GetScroll()
    {
        var scroll = ((ScrollPattern)Window.Find(ViewName).GetCurrentPattern(ScrollPattern.Pattern)).Current;
        return (scroll.HorizontalScrollPercent, scroll.VerticalScrollPercent);
    }

    // ---- シートの見出し ----

    public IReadOnlyList<AutomationElement> Tabs => [.. Window.Find("Sheets")
        .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>()];

    public IReadOnlyList<string> TabNames => [.. Tabs.Select(t => t.Current.Name)];

    public AutomationElement GetTab(string name) => Wait.For($"シート「{name}」の見出しがある", () => Tabs.FirstOrDefault(t => t.Current.Name == name));

    // ---- スライドの一覧 ----

    public IReadOnlyList<AutomationElement> Slides => [.. Window.Find("Slides")
        .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>()];

    public string SelectedSlide => Slides.FirstOrDefault(s => ((SelectionItemPattern)s.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected)?.Current.Name ?? "";

    public void ClickSlide(string name) =>
        Window.Click(UiWindow.GetCenter(Wait.For($"スライド「{name}」が一覧にある", () => Slides.FirstOrDefault(s => s.Current.Name == name)).Current.BoundingRectangle));

    // ---- 開いた画面とメニュー ----

    /// <summary>題名で、設定画面などのウィンドウを探す。</summary>
    public UiWindow GetDialog(string title) => Wait.For($"「{title}」の画面が出ている", () => FindWindow(t => t == title), seconds: 20);

    public bool HasDialog(string title) => FindWindow(t => t == title) is not null;

    /// <summary>開いているメニューから項目を探す。メニューは、本体とは別のウィンドウになっている。</summary>
    public AutomationElement GetMenuItem(string text) => Wait.For($"メニューに「{text}」がある", () => NativeMethods.GetWindows(_process.Id)
        .Where(h => h != Window.Handle)
        .Select(h => new UiWindow(h).TryFind(ControlType.MenuItem, AutomationElement.NameProperty, text))
        .FirstOrDefault(e => e is not null));

    private UiWindow? FindWindow(Predicate<string> isMatch)
    {
        if (_process.HasExited) throw new AssertFailedException($"MsDiffが終了しています（終了コード {_process.ExitCode}）。\n{string.Join("\n", ReadLog())}");
        return NativeMethods.GetWindows(_process.Id).Where(h => isMatch(NativeMethods.GetTitle(h))).Select(h => new UiWindow(h)).FirstOrDefault();
    }

    // ---- 終了 ----

    /// <summary>見えているウィンドウをすべて画像にする。</summary>
    public void SaveImages(string pathWithoutExtension)
    {
        if (_process.HasExited) return;
        new ScreenImage(Window.Handle).Save(pathWithoutExtension + ".png");
        var number = 2;
        foreach (var handle in NativeMethods.GetWindows(_process.Id).Where(h => h != Window.Handle)) new ScreenImage(handle).Save($"{pathWithoutExtension}_{number++}.png");
    }

    /// <summary>利用者と同じように閉じる。閉じなければ終了させる。</summary>
    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.CloseMainWindow();
            if (!_process.WaitForExit(5000)) _process.Kill();
            _process.WaitForExit();
        }

        _process.Dispose();
    }
}
