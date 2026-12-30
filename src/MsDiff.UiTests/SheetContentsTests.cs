using System.Windows.Automation;
using System.Windows.Input;
using MsDiff.App.Rendering;

namespace MsDiff.UiTests;

/// <summary>Excelの数式、書式、図形の中の文字の比較と、旧形式（.xls）。</summary>
[TestClass]
public sealed class SheetContentsTests : UiTest
{
    private static readonly DifferenceColors Colors = DifferenceColors.From(DifferenceColors.Default);

    [TestMethod]
    public void 結果が同じ数式の違いを示しボタンで比べる内容を変えられる()
    {
        OpenAndCompare(TestData.CopySamples(Files, "表サンプル", ".xlsx"));
        Assert.StartsWith("差分 10件", Window.GetText("Summary"));
        Assert.EndsWith("ファイル全体で 17件", Window.GetText("Summary"));

        // 3番目は、結果が同じで数式だけが違うセル
        for (var i = 0; i < 3; i++) Window.Press(Key.Down, ModifierKeys.Alt);
        Wait.UntilEqual("左 F9（数値）", () => Window.GetText("LeftDetailTitle"), "左の詳細欄の題名");
        Assert.Contains("数式：=ROUNDDOWN(E9*(1+$C$3),0)", Window.GetText("LeftDetail"));
        Assert.Contains("数式：=ROUNDUP(E9*(1+$C$3),0)", Window.GetText("RightDetail"));

        App.Compare(() => Window.Click("CompareFormulas"));
        Assert.EndsWith("ファイル全体で 16件", Window.GetText("Summary"));
        App.Compare(() => Window.Click("CompareShapes"));
        Assert.EndsWith("ファイル全体で 12件", Window.GetText("Summary"));

        // 選んだ内容は、設定画面と次の起動に引き継ぐ
        OpenAndCompare((Files.GetPath("表サンプル_旧.xlsx"), Files.GetPath("表サンプル_新.xlsx")));
        Assert.EndsWith("ファイル全体で 12件", Window.GetText("Summary"));
        Window.Click("Settings");
        var dialog = App.GetDialog("設定");
        Assert.AreEqual((ToggleState.Off, ToggleState.Off, ToggleState.Off), (GetState("ComparesFormulas"), GetState("ComparesFormats"), GetState("ComparesShapes")));
        dialog.Click("ComparesFormulas");
        dialog.Click("ComparesShapes");
        App.Compare(() => dialog.Click("Ok"));
        Assert.EndsWith("ファイル全体で 17件", Window.GetText("Summary"));
        Assert.AreEqual(ToggleState.On, ((TogglePattern)Window.Find("CompareShapes").GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState);

        ToggleState GetState(string name) => ((TogglePattern)dialog.Find(name).GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState;
    }

    [TestMethod]
    public void 書式を表示して比べ違いを枠と詳細欄で示す()
    {
        OpenAndCompare(TestData.CopySamples(Files, "表サンプル", ".xlsx"));
        Assert.AreEqual(0, Window.Capture().Count(0xFF1F4E78, App.GetPane(isLeft: true)), "書式を比べないときは、ファイルの色を出さない");

        App.Compare(() => Window.Click("CompareFormats"));
        Assert.EndsWith("ファイル全体で 22件", Window.GetText("Summary"));
        Wait.Until("見出しの塗りつぶしが左右で違う色になっている", () => Window.Capture() is var image
            && image.Count(0xFF1F4E78, App.GetPane(isLeft: true)) > 1000 && image.Count(0xFF548235, App.GetPane(isLeft: false)) > 1000);

        // 2番目は、見出しの行の塗りつぶし
        Window.Press(Key.Down, ModifierKeys.Alt);
        Window.Press(Key.Down, ModifierKeys.Alt);
        Wait.UntilEqual("左 A5（文字列）", () => Window.GetText("LeftDetailTitle"), "左の詳細欄の題名");
        Assert.Contains("塗りつぶし：#1F4E78", Window.GetText("LeftDetail"));
        Assert.Contains("塗りつぶし：#548235", Window.GetText("RightDetail"));
    }

    [TestMethod]
    public void 図形の違いに色を付け押して選びコピーできる()
    {
        OpenAndCompare(TestData.CopySamples(Files, "表サンプル", ".xlsx"));
        Window.Click(UiWindow.GetCenter(App.GetTab("流れ図").Current.BoundingRectangle));
        Wait.Until("図形だけのシートを表示している", () => Window.GetText("Summary").StartsWith("差分 3件　　変更 1・追加 1・削除 1"));

        Window.Press(Key.Down, ModifierKeys.Alt);
        Wait.UntilEqual("左 B7 の図形［TextBox 2］", () => Window.GetText("LeftDetailTitle"), "左の詳細欄の題名");
        Assert.AreEqual("課長が承認する", Window.GetText("LeftDetail"));
        Assert.AreEqual("部長が承認する", Window.GetText("RightDetail"));
        Window.Press(Key.Down, ModifierKeys.Alt);
        Wait.UntilEqual("左　対応する図形なし", () => Window.GetText("LeftDetailTitle"), "左の詳細欄の題名");

        // 左の表で、最初の色付きの図形を押す。文字を避けて、図形の右寄りを選ぶ
        var points = Window.Capture().Find(Colors.Pale, App.GetPane(isLeft: true)).ToArray();
        var line = points.Where(p => p.Y == points[0].Y + 6).ToArray();
        Window.Click(line[line.Length * 3 / 4]);
        Wait.UntilEqual("左 B7 の図形［TextBox 2］", () => Window.GetText("LeftDetailTitle"), "押した図形の詳細");
        Assert.StartsWith("差分 1 / 3", Window.GetText("Summary"));
        ClipboardText.Clear();
        Window.Press(Key.C, ModifierKeys.Control);
        Wait.UntilEqual("課長が承認する", () => ClipboardText.Get(), "クリップボードの文字");
    }

    [TestMethod]
    public void 旧形式のファイルは値だけを比べそのことを知らせる()
    {
        OpenAndCompare(TestData.CopySamples(Files, "表サンプル", ".xls"));
        Assert.EndsWith("ファイル全体で 13件", Window.GetText("Summary"));
        Assert.IsFalse(Window.IsEnabled("CompareFormulas"));
        Window.Click("ShowNotes");
        Assert.Contains("旧形式（.xls）などのファイル", Window.Find("NoteBody").Current.Name);

        // 新しい形式と組み合わせても比べられる
        TestData.CopySamples(Files, "表サンプル", ".xlsx");
        Window.SetText("RightPath", Files.GetPath("表サンプル_旧.xlsx"));
        App.Compare(() => Window.Click("Compare"));
        Assert.AreEqual("差分なし", Window.GetText("Summary"));
    }
}
