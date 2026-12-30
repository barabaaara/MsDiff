using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.Core.Model;

namespace MsDiff.Core.Tests;

[TestClass]
public sealed class ServiceTests
{
    [TestMethod]
    public void 設定を保存して読み直せる()
    {
        using var files = new TestFiles();
        var store = new SettingsStore(files.GetPath("設定/settings.json"));
        Assert.AreEqual(new AppSettings(), store.Load(), "ファイルがなければ初期値");

        var settings = new AppSettings
        {
            SplitDirection = SplitDirection.Stacked,
            IgnoreCase = true,
            ComparesFormulas = false,
            ComparesFormats = true,
            DifferenceColor = "#80C0FF",
            Zoom = 1.25,
            ShowsDetail = false,
            DetailHeight = 200,
            SlideListWidth = 260,
            Window = new WindowPlacement(-10, 20, 800, 600, true),
            UsesGpuInRemoteSession = false,
        };
        store.Save(settings);
        store.Save(settings);
        Assert.AreEqual(settings, store.Load());
    }

    [TestMethod]
    public void 壊れた設定は別名で残し初期値で始める()
    {
        using var files = new TestFiles();
        var path = files.GetPath("settings.json");
        File.WriteAllText(path, "{ 壊れている");
        Assert.AreEqual(new AppSettings(), new SettingsStore(path).Load());
        Assert.IsTrue(File.Exists(files.GetPath("settings.broken.json")));
    }

    [TestMethod]
    public void 設定の範囲外の値は使える値に直す()
    {
        using var files = new TestFiles();
        var path = files.GetPath("settings.json");
        File.WriteAllText(path, """{ "zoom": 99, "detailHeight": -5, "slideListWidth": 9999, "differenceColor": "赤", "splitDirection": "stacked", "知らない項目": 1 }""");
        var settings = new SettingsStore(path).Load();
        Assert.AreEqual(AppSettings.MaxZoom, settings.Zoom);
        Assert.AreEqual(60, settings.DetailHeight);
        Assert.AreEqual(600, settings.SlideListWidth);
        Assert.AreEqual("#FFD800", settings.DifferenceColor);
        Assert.AreEqual(SplitDirection.Stacked, settings.SplitDirection);
    }

    [TestMethod]
    public void 設定ファイルにない項目は初期値になる()
    {
        using var files = new TestFiles();
        var path = files.GetPath("settings.json");
        File.WriteAllText(path, """{ "ignoreCase": true }""");
        Assert.AreEqual(new AppSettings { IgnoreCase = true }, new SettingsStore(path).Load());
    }

    [TestMethod]
    public void 記録にはファイル名を含む説明文を書かず決まった数まで残す()
    {
        using var files = new TestFiles();
        Log.Folder = files.GetPath("logs");
        Log.Error("比較", new CompareException(CompareError.NotFound, @"C:\秘密.xlsx", new FileNotFoundException(@"Could not find file 'C:\秘密.xlsx'")));
        var text = File.ReadAllText(files.GetPath("logs/msdiff.log"));
        Assert.DoesNotContain("秘密", text);
        Assert.Contains(nameof(FileNotFoundException), text);

        for (var i = 0; i < 5; i++)
        {
            File.AppendAllText(files.GetPath("logs/msdiff.log"), new string('x', (1 << 20) + 1));
            Log.Time("起動", TimeSpan.FromSeconds(1));
        }

        Assert.HasCount(3, Directory.GetFiles(files.GetPath("logs")));
    }

    [TestMethod]
    public void 比べていない内容を種類ごとの文にする()
    {
        var left = new Workbook([], [], false, 8, [new ReadNote(NoteKind.Drawing, "概要"), new ReadNote(NoteKind.FormulaWithoutValue, "計算", 3)]);
        var right = new Workbook([], [], false, 8, [new ReadNote(NoteKind.Drawing, "概要"), new ReadNote(NoteKind.Drawing, "図"), new ReadNote(NoteKind.UnreadableSheet, "破損")]);
        var messages = NoteMessages.Create(new WorkbookComparison(left, right, []));
        Assert.HasCount(3, messages);
        Assert.AreEqual("壊れていて読めないシート：右の「破損」", messages[0]);
        Assert.EndsWith("：「概要」、右の「図」", messages[1]);
        Assert.EndsWith("：左の「計算」（3件）", messages[2]);
        Assert.IsEmpty(NoteMessages.Create(new WorkbookComparison(left with { Notes = [] }, left with { Notes = [] }, [])));
    }
}
