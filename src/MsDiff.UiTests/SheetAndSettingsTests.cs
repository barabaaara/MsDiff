using System.Windows.Automation;
using System.Windows.Input;
using MsDiff.App.Rendering;

namespace MsDiff.UiTests;

/// <summary>シートの切り替えと組み合わせ、設定。</summary>
[TestClass]
public sealed class SheetAndSettingsTests : UiTest
{
    [TestMethod]
    public void シートを切り替えられる()
    {
        OpenAndCompare(TestData.CreateSample(Files));
        CollectionAssert.AreEqual(new[] { "一覧", "変更なし", "旧名", "新名" }, App.TabNames.ToArray());
        Window.Click(UiWindow.GetCenter(App.GetTab("変更なし").Current.BoundingRectangle));
        Wait.UntilEqual("このシートは差分なし（ファイル全体で 6件）", () => Window.GetText("Summary"), "ステータスバー");
        Window.Press(Key.PageDown, ModifierKeys.Control);
        Wait.Until("削除されたシートを表示している", () => Window.GetText("Summary").Contains("変更 0・追加 0・削除 1"));
        Window.Press(Key.PageUp, ModifierKeys.Control);
        Window.Press(Key.PageUp, ModifierKeys.Control);
        Wait.Until("最初のシートに戻っている", () => Window.GetText("Summary").StartsWith("差分 4件"));
    }

    [TestMethod]
    public void 名前の違うシートを組にして元にも戻せる()
    {
        OpenAndCompare(TestData.CreateSample(Files));
        OpenMenu("新名");
        ((ExpandCollapsePattern)App.GetMenuItem("左のシートを選ぶ").GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        App.Compare(() => Invoke("旧名"));
        CollectionAssert.AreEqual(new[] { "一覧", "変更なし", "旧名 ⇔ 新名" }, App.TabNames.ToArray());
        Assert.AreEqual("差分 1件", App.GetTab("旧名 ⇔ 新名").Current.HelpText);

        OpenMenu("旧名 ⇔ 新名");
        App.Compare(() => Invoke("すべて元の組み合わせに戻す"));
        CollectionAssert.AreEqual(new[] { "一覧", "変更なし", "旧名", "新名" }, App.TabNames.ToArray());

        void OpenMenu(string tab)
        {
            Window.Activate();
            Input.RightClick(UiWindow.GetCenter(App.GetTab(tab).Current.BoundingRectangle));
        }

        void Invoke(string item) => ((InvokePattern)App.GetMenuItem(item).GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }

    [TestMethod]
    public void 無視する違いを変えるとすぐに比べ直す()
    {
        var left = TestData.Create(Files, "左.xlsx", ["Abc"], ["x y"], ["ＫＬ"]);
        var right = TestData.Create(Files, "右.xlsx", ["abc"], ["xy"], ["KL"]);
        OpenAndCompare((left, right));
        Assert.StartsWith("差分 3件", Window.GetText("Summary"));

        App.Compare(() => ChangeSettings(d => d.Click("IgnoreCase")));
        Assert.StartsWith("差分 2件", Window.GetText("Summary"));

        App.Compare(() => ChangeSettings(d =>
        {
            d.Click("IgnoreWhitespace");
            d.Click("IgnoreWidth");
        }));
        Assert.AreEqual("差分なし", Window.GetText("Summary"));
    }

    [TestMethod]
    public void 差分の色を変えられる()
    {
        const uint blue = 0xFF80C0FF;
        OpenAndCompare(TestData.CreateSample(Files));
        ChangeSettings(d =>
        {
            d.SetText("DifferenceColor", "#12");
            Wait.Until("色の書き方の説明が出ている", () => d.GetText("ColorError").Length > 0);
            d.Click("Ok");
            Assert.IsTrue(App.HasDialog("設定"), "正しくない色では閉じない");
            d.SetText("DifferenceColor", DifferenceColors.Format(blue));
        });

        Wait.Until("新しい色になっている", () => Window.Capture() is var image
            && image.Count(blue, App.GetPane(isLeft: true)) > 200 && image.Count(blue, Window.GetBounds("LeftVerticalBar")) > 20
            && image.Count(DifferenceColors.Default, Window.Bounds) == 0);
    }

    [TestMethod]
    public void 設定とウィンドウの位置を次の起動に引き継ぐ()
    {
        var files = TestData.CreateSample(Files);
        OpenAndCompare(files);
        ChangeSettings(d =>
        {
            d.Click("IgnoreCase");
            d.SetText("DifferenceColor", "#80C0FF");
        });
        Window.Click("Stacked");
        Window.Click("ShowDetail");
        Window.Press(Key.OemPlus, ModifierKeys.Control);
        Wait.UntilEqual("拡大率 110%", () => Window.GetStatus("Table"), "表の状態");

        var bounds = Window.Bounds;
        NativeMethods.SetWindowPos(Window.Handle, 0, (int)bounds.Left + 40, (int)bounds.Top + 30, (int)bounds.Width - 100, (int)bounds.Height - 50, NativeMethods.NoZOrder);
        Wait.Until("ウィンドウが動いている", () => Window.Bounds != bounds);
        bounds = Window.Bounds;

        OpenAndCompare(files);
        var after = Window.Bounds;
        foreach (var (expected, actual) in new[] { (bounds.Left, after.Left), (bounds.Top, after.Top), (bounds.Width, after.Width), (bounds.Height, after.Height) })
            Assert.AreEqual(expected, actual, 2);
        Assert.AreEqual("拡大率 110%", Window.GetStatus("Table"));
        Assert.IsGreaterThan(App.GetPane(isLeft: true).Bottom, App.GetPane(isLeft: false).Top, "上下に並ぶ");
        Assert.IsFalse(Window.IsVisible("LeftDetail"), "詳細欄は閉じたまま");

        Window.Click("Settings");
        var dialog = App.GetDialog("設定");
        Assert.AreEqual(ToggleState.On, ((TogglePattern)dialog.Find("IgnoreCase").GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState);
        Assert.AreEqual("#80C0FF", dialog.GetText("DifferenceColor"));
        dialog.Click("Cancel");
    }

    /// <summary>設定画面を開いて変更し、OKで閉じる。</summary>
    private void ChangeSettings(Action<UiWindow> change)
    {
        Window.Click("Settings");
        var dialog = App.GetDialog("設定");
        change(dialog);
        dialog.Click("Ok");
        Wait.Until("設定画面が閉じている", () => !App.HasDialog("設定"));
    }
}
