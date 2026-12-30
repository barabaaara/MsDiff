using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using MsDiff.Core.Tests;

namespace MsDiff.UiTests;

/// <summary>ファイルの指定、読み直し、エラーの表示。</summary>
[TestClass]
public sealed class FileTests : UiTest
{
    [TestMethod]
    public void 参照ボタンでファイルを選べる()
    {
        var files = TestData.CreateSample(Files);
        Open();
        Choose("LeftPathBrowse", files.Left);
        Wait.UntilEqual(files.Left, () => Window.GetText("LeftPath"), "左のファイル");
        App.Compare(() => Choose("RightPathBrowse", files.Right));
        Assert.AreEqual(files.Right, Window.GetText("RightPath"));

        void Choose(string button, string path)
        {
            const string fileNameBox = "1148"; // Windowsの「開く」画面にある、ファイル名の欄の番号
            Window.Click(button);
            var dialog = App.GetDialog("比較するファイルを選ぶ");
            var box = Wait.For("ファイル名の欄がある", () => dialog.TryFind(ControlType.Edit, AutomationElement.AutomationIdProperty, fileNameBox));
            ((ValuePattern)box.GetCurrentPattern(ValuePattern.Pattern)).SetValue(path);
            box.SetFocus();
            dialog.Press(Key.Enter);
        }
    }

    [TestMethod]
    public void ファイルを1つずつドロップすると落とした側に入る()
    {
        var files = TestData.CreateSample(Files);
        Open();
        Drop(isLeft: false, files.Right);
        Wait.UntilEqual(files.Right, () => Window.GetText("RightPath"), "右のファイル");
        Assert.AreEqual("", Window.GetText("LeftPath"));
        App.Compare(() => Drop(isLeft: true, files.Left));
        Assert.AreEqual(files.Left, Window.GetText("LeftPath"));
    }

    [TestMethod]
    public void 二つ同時にドロップすると左右に入り比較が始まる()
    {
        var files = TestData.CreateSample(Files);
        Open();
        App.Compare(() => Drop(isLeft: true, files.Left, files.Right));
        Assert.AreEqual(files.Left, Window.GetText("LeftPath"));
        Assert.AreEqual(files.Right, Window.GetText("RightPath"));
    }

    private void Drop(bool isLeft, params string[] paths)
    {
        Window.Activate();
        var bounds = Window.Bounds;
        using var source = new FileDragSource(new Point(bounds.Left + bounds.Width / 2, bounds.Bottom - 40), paths);
        Input.Drag(source.Center, new Point(bounds.Left + bounds.Width * (isLeft ? 0.25 : 0.75), bounds.Top + bounds.Height * 0.5));
    }

    [TestMethod]
    public void F5で読み直すと変更が反映される()
    {
        var left = TestData.Create(Files, "左.xlsx", ["値1"], ["値2"]);
        var right = TestData.Create(Files, "右.xlsx", ["値1"], ["値2"]);
        OpenAndCompare((left, right));
        Assert.AreEqual("差分なし", Window.GetText("Summary"));

        File.Copy(TestData.Create(Files, "変更後.xlsx", ["値1"], ["値3"]), right, overwrite: true);
        App.Compare(() => Window.Press(Key.F5));
        Assert.Contains("差分 1件", Window.GetText("Summary"));
    }

    [TestMethod]
    public void 左右を入れ替えられる()
    {
        var files = TestData.CreateSample(Files);
        OpenAndCompare(files);
        App.Compare(() => Window.Click("Swap"));
        Assert.AreEqual(files.Right, Window.GetText("LeftPath"));
        Assert.AreEqual(files.Left, Window.GetText("RightPath"));
        Assert.Contains("変更 2・追加 1・削除 1", Window.GetText("Summary"));
    }

    [TestMethod]
    public void ほかのソフトが開いているファイルも比較でき元のファイルは変わらない()
    {
        var files = TestData.CreateSample(Files);
        string[] paths = [files.Left, files.Right];
        var before = paths.Select(p => (File.GetLastWriteTimeUtc(p), Convert.ToHexString(File.ReadAllBytes(p)))).ToArray();

        // Excelと同じように、書き込みもできる状態で開いておく
        using (new FileStream(files.Left, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        using (new FileStream(files.Right, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            OpenAndCompare(files);
            Assert.Contains("差分 4件", Window.GetText("Summary"));
        }

        var after = paths.Select(p => (File.GetLastWriteTimeUtc(p), Convert.ToHexString(File.ReadAllBytes(p)))).ToArray();
        CollectionAssert.AreEqual(before, after);
    }

    [TestMethod]
    public void Escで比較を中止できる()
    {
        OpenAndCompare(TestData.GetLargeFiles());
        Window.Press(Key.F5);
        Window.Press(Key.Escape);
        Wait.UntilEqual("比較を中止しました。", () => Window.GetText("Message"), "画面の文");
        Assert.HasCount(1, App.GetTimes("比較から表示まで"), "中止した比較の結果は表示しない");
    }

    [TestMethod]
    [DataRow("パスワード付き.xlsx", "パスワード付きのため比較できません")]
    [DataRow("旧形式_パスワード付き.xls", "パスワード付きのため比較できません")]
    [DataRow("壊れている.xlsx", "壊れているか、拡張子と中身が合っていない可能性があります")]
    [DataRow("メモ.txt", "対応していない種類のファイルです")]
    [DataRow("文書.docx", "左右で種類の違うファイルは比較できません")]
    [DataRow("ない.xlsx", "が見つかりません")]
    public void 比較できない理由を表示し別のファイルをすぐ指定できる(string name, string expected)
    {
        var path = Files.GetPath(name);
        if (name.Contains("パスワード")) File.Copy(Path.Combine(AppContext.BaseDirectory, "Samples", name), path);
        else if (!name.StartsWith("ない")) File.WriteAllText(path, "Excelではない中身");

        var files = TestData.CreateSample(Files);
        Open(files.Left, path);
        Wait.Until($"理由に「{expected}」がある", () => Window.GetText("Message").Contains(expected));

        Window.SetText("RightPath", files.Right);
        App.Compare(() => Window.Click("Compare"));
        Assert.Contains("差分 4件", Window.GetText("Summary"));
    }

    [TestMethod]
    public void 比べていない内容を帯で知らせる()
    {
        const string formula = "<sheetData><row r=\"1\"><c r=\"A1\"><f>1+1</f></c></row></sheetData>"; // 計算結果が保存されていない数式
        var left = new XlsxBuilder().AddSheetXml("計算", formula).Save(Files, "左.xlsx");
        var right = new XlsxBuilder().AddSheetXml("計算", formula).Save(Files, "右.xlsx");
        OpenAndCompare((left, right));
        Assert.AreEqual("比べていない内容があります。", Window.GetText("NoteTitle"));
        Assert.IsFalse(Window.IsVisible("NoteBody"));

        Window.Click("ShowNotes");
        Assert.Contains("「計算」（1件）", Window.Find("NoteBody").Current.Name);
        Window.Click("CloseNotes");
        Wait.Until("帯が消えている", () => !Window.IsVisible("NoteTitle"));
    }
}
