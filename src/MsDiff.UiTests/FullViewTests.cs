using System.Windows;
using System.Windows.Input;
using MsDiff.App.Rendering;

namespace MsDiff.UiTests;

/// <summary>WordとPowerPointの実物表示。互換モードと、PCに入っているOfficeを使うモードの両方を確かめる。</summary>
[TestClass]
public sealed class FullViewTests : UiTest
{
    [TestMethod]
    public void 互換モードでWordの見た目を並べて差分を移動する()
    {
        WriteSettings(("fullViewMode", "Compatible"));
        OpenAndCompare(TestData.CopySamples(Files, "サンプル", ".docx"));
        Assert.AreEqual("Document", App.ViewName, "初期値は簡易表示");
        ShowFullView();
        Assert.AreEqual("互換モードで表示しています。見た目がOfficeと違う場合があります。", Window.GetText("ModeNote"));
        CheckWord();

        // 簡易表示に戻しても、見ていた差分のままになる。もう一度切り替えるときは、準備をやり直さない
        Window.Click("SimpleView");
        Wait.UntilEqual("Document", () => App.ViewName, "表示中のビュー");
        WaitForDifference(3);
        Assert.IsFalse(Window.IsVisible("ModeNote"));
        ShowFullView();
        WaitForDifference(3);
        Assert.HasCount(1, App.GetTimes("実物表示の準備"));
    }

    [TestMethod]
    public void 互換モードでPowerPointの見た目を並べて差分を移動する()
    {
        WriteSettings(("fullViewMode", "Compatible"));
        OpenAndCompare(TestData.CopySamples(Files, "説明資料", ".pptx"));
        ShowFullView();
        CheckSlides();
    }

    [TestMethod]
    public void OfficeモードでWordの見た目を並べる()
    {
        RequireOffice(".docx");
        WriteSettings(("fullViewMode", "Office"));
        OpenAndCompare(TestData.CopySamples(Files, "サンプル", ".docx"));
        ShowFullView();
        Assert.IsFalse(Window.IsVisible("ModeNote"), $"互換モードになった：{Window.GetText("ModeNote")}");
        CheckWord();
    }

    [TestMethod]
    public void OfficeモードでPowerPointの見た目を並べる()
    {
        RequireOffice(".pptx");
        WriteSettings(("fullViewMode", "Office"));
        OpenAndCompare(TestData.CopySamples(Files, "説明資料", ".pptx"));
        ShowFullView();
        Assert.IsFalse(Window.IsVisible("ModeNote"), $"互換モードになった：{Window.GetText("ModeNote")}");
        CheckSlides();
    }

    /// <summary>WordまたはPowerPointが入っていないPCでは、テストを飛ばす。</summary>
    public static void RequireOffice(string extension)
    {
        if (Type.GetTypeFromProgID(extension == ".docx" ? "Word.Application" : "PowerPoint.Application") is null) Assert.Inconclusive("このPCにOfficeが入っていないため、確かめられません。");
    }

    private void ShowFullView()
    {
        Window.Click("FullView");
        App.WaitForPages();
        WaitForColor();
    }

    /// <summary>左右の両方に、差分の色が見えるまで待つ。ページの中の色は、差分の番号を入れるために、設定の色から少しだけ変えてある。</summary>
    private void WaitForColor() => Wait.Until("左右のページに差分の色が出ている", () => Window.Capture() is var image
        && new[] { true, false }.All(isLeft => image.Count(DifferenceColors.Default, App.GetPane(isLeft), tolerance: 15) > 100));

    private void WaitForDifference(int number) => Wait.Until($"{number}番目の差分を表示している", () => Window.GetText("Summary").StartsWith($"差分 {number} / "));

    private void MoveTo(int number)
    {
        Window.Press(Key.Down, ModifierKeys.Alt);
        WaitForDifference(number);
        Wait.Until("ページを描き終わっている", () => !Window.GetStatus("Pages").Contains("描画中"));
    }

    private void CheckWord()
    {
        Assert.StartsWith("差分 19件", Window.GetText("Summary"));
        foreach (var isLeft in new[] { true, false })
            Assert.IsGreaterThan(20, Window.Capture().Count(DifferenceColors.Default, Window.GetBounds(isLeft ? "LeftVerticalBar" : "RightVerticalBar")), "スクロールバーの印");

        // 1つ目は右だけにある表の行。左は、対応する位置を見せる
        MoveTo(1);
        Assert.AreEqual("左　対応する箇所なし", Window.GetText("LeftDetailTitle"));
        Assert.AreEqual(0, CountFrame(isLeft: true));
        Assert.IsGreaterThan(50, CountFrame(isLeft: false), "現在の差分の枠");
        MoveTo(2);
        foreach (var isLeft in new[] { true, false }) Assert.IsGreaterThan(50, CountFrame(isLeft), "現在の差分の枠");
        MoveTo(3);
        Assert.DoesNotContain("実物表示に出ていません", Window.GetText("Summary"));
        CheckScroll();
    }

    private int CountFrame(bool isLeft) => Window.Capture().Count(Theme.Current, App.GetPane(isLeft));

    /// <summary>ホイールで動き、Homeで先頭に戻り、拡大すると横にも動く。</summary>
    private void CheckScroll()
    {
        Window.Press(Key.Home);
        Wait.UntilEqual(0, () => App.GetScroll().Y, "縦の位置");
        Input.Wheel(UiWindow.GetCenter(App.GetPane(isLeft: false)), -3);
        Wait.Until("下へ動いている", () => App.GetScroll().Y > 0);
        Assert.IsFalse(Window.IsVisible("LeftHorizontalBar"));

        Window.Press(Key.OemPlus, ModifierKeys.Control);
        Wait.Until("横のスクロールバーが出ている", () => Window.IsVisible("LeftHorizontalBar") && Window.GetStatus("Pages").StartsWith("拡大率 110%"));
        Window.Press(Key.D0, ModifierKeys.Control);
        Wait.Until("元の大きさに戻っている", () => !Window.IsVisible("LeftHorizontalBar"));
    }

    private void CheckSlides()
    {
        Assert.StartsWith("差分 12件", Window.GetText("Summary"));
        App.ClickSlide("4 役割の分担");
        WaitForDifference(5);
        WaitForColor();
        foreach (var isLeft in new[] { true, false }) Assert.IsGreaterThan(50, CountFrame(isLeft), "現在の差分の枠");

        // ノートはページに出ないので、詳細欄で確かめるように知らせる
        Window.Press(Key.Up, ModifierKeys.Alt);
        WaitForDifference(4);
        Assert.Contains("実物表示に出ていません", Window.GetText("Summary"));
        Assert.Contains("［ノート］", Window.GetText("RightDetailTitle"));
        Assert.AreEqual("3 予約は3つの段階で進む", App.SelectedSlide);
    }

    [TestMethod]
    public void 設定で実物表示を選ぶと初めから見せる()
    {
        OpenAndCompare(TestData.CopySamples(Files, "サンプル", ".docx"));
        Window.Click("Settings");
        var dialog = App.GetDialog("設定");
        dialog.Select("WordView", "実物表示");
        dialog.Select("FullViewMode", "互換モード（Officeを使わない）");
        dialog.Click("Ok");
        App.WaitForPages();

        // 次の起動でも、比べ終わると自動で切り替わる
        OpenAndCompare((Files.GetPath("サンプル_旧.docx"), Files.GetPath("サンプル_新.docx")));
        App.WaitForPages();
        Assert.IsTrue(Window.IsVisible("ModeNote"));

        // PowerPointの設定は別に持っている
        var (left, right) = TestData.CopySamples(Files, "説明資料", ".pptx");
        Window.SetText("LeftPath", left);
        Window.SetText("RightPath", right);
        App.Compare(() => Window.Click("Compare"));
        Assert.AreEqual("Document", App.ViewName);
        Assert.IsFalse(Window.IsVisible("ModeNote"));

        // Excelには実物表示がない
        var table = TestData.CreateSample(Files);
        Window.SetText("LeftPath", table.Left);
        Window.SetText("RightPath", table.Right);
        App.Compare(() => Window.Click("Compare"));
        Wait.Until("切り替えのボタンが隠れている", () => !Window.IsVisible("FullView"));
    }

    [TestMethod]
    public void 準備の間は簡易表示を操作できて中止もできる()
    {
        WriteSettings(("fullViewMode", "Compatible"));
        OpenAndCompare(TestData.CopySamples(Files, "長い文書", ".docx"));
        Window.Click("FullView");
        Wait.Until("準備の状況が出ている", () => Window.IsVisible("CancelCompare") && Window.GetText("State").StartsWith("実物表示を準備しています"));
        Window.Press(Key.Down, ModifierKeys.Alt);
        WaitForDifference(1);
        Assert.AreEqual("Document", App.ViewName);
        Window.Press(Key.Escape);
        Wait.UntilEqual("実物表示の準備を中止しました。", () => Window.GetText("State"), "状態の表示");
        Assert.AreEqual("Document", App.ViewName);
        Assert.IsFalse(Window.IsVisible("CancelCompare"));

        ShowFullView();
        WaitForDifference(1);
    }

    [TestMethod]
    public void 比べた後でファイルが変わっていたら比べ直してから見せる()
    {
        WriteSettings(("fullViewMode", "Compatible"));
        var (left, right) = TestData.CopySamples(Files, "サンプル", ".docx");
        OpenAndCompare((left, right));
        Assert.StartsWith("差分 19件", Window.GetText("Summary"));
        File.Copy(left, right, overwrite: true);
        File.SetLastWriteTime(right, DateTime.Now);
        App.Compare(() => Window.Click("FullView"));
        App.WaitForPages();
        Assert.AreEqual("差分なし", Window.GetText("Summary"));
    }

    [TestMethod]
    public void 一時ファイルは比較を閉じたときに消す()
    {
        WriteSettings(("fullViewMode", "Compatible"));
        OpenAndCompare(TestData.CopySamples(Files, "サンプル", ".docx"));
        ShowFullView();
        var folder = App.GetWorkFolders().Single();
        Assert.HasCount(1, Directory.GetDirectories(folder), "左右のファイルの作業用コピー");

        App.Compare(() => Window.Press(Key.F5));
        App.WaitForPages();
        Wait.Until("前の比較の分が消えている", () => Directory.GetDirectories(folder).Length == 1);

        Close();
        Assert.IsFalse(Directory.Exists(folder), "終了したときに、すべて消える");
    }
}
