using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using MsDiff.App.Rendering;

namespace MsDiff.UiTests;

/// <summary>差分の表示と、表の操作。</summary>
[TestClass]
public sealed partial class ViewTests : UiTest
{
    [TestInitialize]
    public void OpenSample() => OpenAndCompare(TestData.CreateSample(Files));

    [TestMethod]
    public void 差分を黄色で示しスクロールバーに印を付ける()
    {
        var colors = DifferenceColors.From(DifferenceColors.Default);
        var image = Wait.For("左右の違うセルが黄色になっている", () => Window.Capture() is var captured
            && captured.Count(colors.Strong, App.GetPane(isLeft: true)) > 200 && captured.Count(colors.Strong, App.GetPane(isLeft: false)) > 200 ? captured : null);
        foreach (var bar in new[] { "LeftVerticalBar", "RightVerticalBar" })
            Assert.IsGreaterThan(20, image.Count(colors.Strong, Window.GetBounds(bar)), $"{bar}の印");

        // 100行目のZ列は見えていないので、横の印は薄い
        foreach (var bar in new[] { "LeftHorizontalBar", "RightHorizontalBar" })
            Assert.IsGreaterThan(20, image.Count(colors.WeakMark, Window.GetBounds(bar)), $"{bar}の印");
    }

    /// <summary>
    /// 表の位置に1ピクセル未満の端数があると、線が2つのピクセルににじみ、文字もぼやける。
    /// 線が本来の色のまま1ピクセルで描かれているかで判定する。
    /// </summary>
    [TestMethod]
    public void 表の線と文字がピクセルに揃いぼやけない()
    {
        CheckBothPanes("左右");
        Window.Click("Stacked");
        Wait.Until("上下に並んでいる", () => App.GetPane(isLeft: false).Top > App.GetPane(isLeft: true).Bottom);
        CheckBothPanes("上下");

        void CheckBothPanes(string direction)
        {
            foreach (var isLeft in new[] { true, false })
            {
                var pane = App.GetPane(isLeft);
                var name = $"{direction}の{(isLeft ? "1つ目" : "2つ目")}の表";
                Wait.Until($"{name}の線がぼやけていない", () =>
                {
                    var points = Window.Capture().Find(Theme.GridLine, pane).ToArray();
                    var horizontal = points.GroupBy(p => p.Y).Count(g => g.Count() > pane.Width / 2);
                    var vertical = points.GroupBy(p => p.X).Count(g => g.Count() > pane.Height / 2);
                    return horizontal >= 3 && vertical >= 3;
                }, seconds: 5);
            }
        }
    }

    [TestMethod]
    public void 差分をキーとボタンで順に移動できる()
    {
        Assert.StartsWith("差分 4件", Window.GetText("Summary"));
        Window.Press(Key.Down, ModifierKeys.Alt);
        WaitForDifference(1);
        Assert.IsFalse(Window.IsEnabled("PreviousDifference"), "最初の差分では「前の差分」を押せない");

        Window.Press(Key.Down, ModifierKeys.Alt);
        WaitForDifference(2);
        Assert.AreEqual("左 Z100（文字列）", Window.GetText("LeftDetailTitle"));
        var scroll = App.GetScroll();
        Assert.IsGreaterThan(0, scroll.X, "横の位置");
        Assert.IsGreaterThan(0, scroll.Y, "縦の位置");
        Wait.Until("現在の差分に枠が付いている", () => Window.Capture().Count(Theme.Current, App.GetPane(isLeft: true)) > 50);

        Window.Click("NextDifference");
        WaitForDifference(3);
        Assert.AreEqual("左　対応するセルなし", Window.GetText("LeftDetailTitle"));
        Window.Click("NextDifference");
        WaitForDifference(4);
        Assert.IsFalse(Window.IsEnabled("NextDifference"), "最後の差分では「次の差分」を押せない");
        Window.Press(Key.Up, ModifierKeys.Alt);
        WaitForDifference(3);
    }

    private void WaitForDifference(int number) =>
        Wait.Until($"{number}番目の差分を表示している", () => Window.GetText("Summary").StartsWith($"差分 {number} / 4"));

    [TestMethod]
    public void スクロールバーの印を押すと差分へ移動する()
    {
        foreach (var bar in new[] { "LeftVerticalBar", "RightVerticalBar" })
        {
            Window.Press(Key.Home, ModifierKeys.Control);
            Wait.Until("先頭に戻っている", () => App.GetScroll().Y == 0);
            var marks = Wait.For($"{bar}に印が出ている", () => Window.Capture().Find(DifferenceColors.Default, Window.GetBounds(bar)).ToArray() is { Length: > 0 } m ? m : null);
            Window.Click(marks[^1]); // 一番下の印
            WaitForDifference(4);
            Assert.IsGreaterThan(50, App.GetScroll().Y);
            Window.Press(Key.Up, ModifierKeys.Alt);
            WaitForDifference(3);
        }
    }

    [TestMethod]
    public void 左右と上下を切り替え境目を動かせる()
    {
        var (left, right) = (App.GetPane(isLeft: true), App.GetPane(isLeft: false));
        Assert.AreEqual(left.Top, right.Top, 1);
        Assert.IsGreaterThan(left.Right, right.Left);

        Window.Click("Stacked");
        Wait.Until("上下に並んでいる", () => App.GetPane(isLeft: false).Top > App.GetPane(isLeft: true).Bottom);
        (left, right) = (App.GetPane(isLeft: true), App.GetPane(isLeft: false));
        Assert.AreEqual(left.Left, right.Left, 1);
        Assert.AreEqual(left.Height, right.Height, 3);

        var center = UiWindow.GetCenter(Window.GetBounds("PaneSplitter"));
        Input.Drag(center, center + new Vector(0, 60));
        Wait.Until("上の表が高くなっている", () => Math.Abs(App.GetPane(isLeft: true).Height - left.Height - 60) < 10);

        Input.DoubleClick(UiWindow.GetCenter(Window.GetBounds("PaneSplitter")));
        Wait.Until("元の高さに戻っている", () => Math.Abs(App.GetPane(isLeft: true).Height - left.Height) < 3);

        Window.Click("SideBySide");
        Wait.Until("左右に並んでいる", () => App.GetPane(isLeft: false).Left > App.GetPane(isLeft: true).Right);
    }

    [TestMethod]
    public void 幅を狭くするとツールバーは1行のままアイコンだけになる()
    {
        string[] names = ["Compare", "Swap", "PreviousDifference", "NextDifference", "SideBySide", "Stacked", "CompareFormulas", "CompareFormats", "CompareShapes", "Zoom", "ShowDetail", "Settings"];
        var width = Window.GetBounds("Settings").Width;
        var bounds = Window.Bounds;
        NativeMethods.SetWindowPos(Window.Handle, 0, 0, 0, (int)(bounds.Width * 0.65), (int)bounds.Height, NativeMethods.NoMove | NativeMethods.NoZOrder);
        Wait.Until("「設定」の文字が隠れている", () => Window.GetBounds("Settings").Width < width * 0.7);

        var buttons = names.Select(Window.GetBounds).ToArray();
        foreach (var (name, button) in names.Zip(buttons))
        {
            Assert.AreEqual(buttons[0].Top, button.Top, 1, $"{name}の縦の位置");
            Assert.IsLessThan(Window.Bounds.Right, button.Right, $"{name}の右端");
        }

        for (var i = 1; i < buttons.Length; i++) Assert.IsGreaterThanOrEqualTo(buttons[i - 1].Right, buttons[i].Left, $"{names[i]}は、左のボタンと重ならない");
    }

    [TestMethod]
    public void 詳細欄に全文と違う文字を出し高さを変えられる()
    {
        Window.Press(Key.Down, ModifierKeys.Alt);
        Wait.UntilEqual("左 B5（文字列）", () => Window.GetText("LeftDetailTitle"), "左の詳細欄の題名");
        Assert.AreEqual("取込005", Window.GetText("LeftDetail"));
        Assert.AreEqual("登録005", Window.GetText("RightDetail"));
        Wait.Until("違う文字に色が付いている", () => new[] { "LeftDetail", "RightDetail" }.All(n => Window.Capture().Count(DifferenceColors.Default, Window.GetBounds(n)) > 50));

        var height = Window.GetBounds("LeftDetail").Height;
        var splitter = UiWindow.GetCenter(Window.GetBounds("DetailSplitter"));
        Input.Drag(splitter, splitter + new Vector(0, -60));
        Wait.Until("詳細欄が高くなっている", () => Math.Abs(Window.GetBounds("LeftDetail").Height - height - 60) < 10);

        Window.Click("ShowDetail");
        Wait.Until("詳細欄が閉じている", () => !Window.IsVisible("LeftDetail"));
        Window.Click("ShowDetail");
        Wait.UntilEqual("取込005", () => Window.GetText("LeftDetail"), "開き直した詳細欄");
    }

    [TestMethod]
    public void 範囲をドラッグで選んでコピーできる()
    {
        // 押した場所のセルを詳細欄で確かめてから、その間をドラッグする
        var pane = App.GetPane(isLeft: true);
        var from = pane.TopLeft + new Vector(150, 80);
        var to = pane.TopLeft + new Vector(350, 200);
        var last = ClickCell(to);
        var first = ClickCell(from);
        Assert.IsLessThan(last.Row, first.Row);
        Assert.IsLessThan(last.Column, first.Column);

        Input.Drag(from, to);
        ClipboardText.Clear();
        Window.Press(Key.C, ModifierKeys.Control);
        Wait.UntilEqual("コピーしました", () => Window.GetText("State"), "ステータスバー");

        var expected = string.Join("\r\n", TestData.CreateSampleRows()[first.Row..(last.Row + 1)].Select(r => string.Join("\t", r[first.Column..(last.Column + 1)])));
        Assert.AreEqual(expected, ClipboardText.Get());
    }

    /// <summary>左の表のセルを押して、行と列の番号（0から）を返す。</summary>
    private (int Row, int Column) ClickCell(Point point)
    {
        var before = Window.GetText("LeftDetailTitle");
        Window.Click(point);
        var title = Wait.For("押したセルが詳細欄に出ている", () => Window.GetText("LeftDetailTitle") is { Length: > 0 } t && t != before ? t : null);
        var match = CellTitle().Match(title);
        Assert.IsTrue(match.Success, title);
        return (int.Parse(match.Groups[2].Value) - 1, match.Groups[1].Value.Aggregate(0, (n, c) => n * 26 + c - 'A' + 1) - 1);
    }

    [GeneratedRegex(@"^左 ([A-Z]+)(\d+)（")]
    private static partial Regex CellTitle();

    [TestMethod]
    public void 拡大と縮小ができる()
    {
        var center = UiWindow.GetCenter(App.GetPane(isLeft: true));
        Window.Click(center);
        Assert.AreEqual("拡大率 100%", Window.GetStatus("Table"));
        Input.Wheel(center, 1, ModifierKeys.Control);
        WaitForZoom(110);
        Input.Wheel(center, -2, ModifierKeys.Control);
        WaitForZoom(90);
        Window.Press(Key.D0, ModifierKeys.Control);
        WaitForZoom(100);

        var zoom = Window.Find("Zoom");
        ((ExpandCollapsePattern)zoom.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        var item = Wait.For("150%の項目がある", () => zoom.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "150%")));
        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        WaitForZoom(150);
        ((ExpandCollapsePattern)zoom.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();

        void WaitForZoom(int percent) => Wait.UntilEqual($"拡大率 {percent}%", () => Window.GetStatus("Table"), "表の状態");
    }

    [TestMethod]
    public void ホイールとキーとつまみでスクロールできる()
    {
        // 左右のどちらで操作しても、同じ位置が一緒に動く
        var (left, right) = (UiWindow.GetCenter(App.GetPane(isLeft: true)), UiWindow.GetCenter(App.GetPane(isLeft: false)));
        Window.Click(left);
        Assert.AreEqual((0d, 0d), App.GetScroll());
        Input.Wheel(left, -3);
        Wait.Until("下へ動いている", () => App.GetScroll().Y > 0);
        var y = App.GetScroll().Y;
        Input.Wheel(right, -3);
        Wait.Until("さらに下へ動いている", () => App.GetScroll().Y > y);
        Input.Wheel(right, -3, ModifierKeys.Shift);
        Wait.Until("右へ動いている", () => App.GetScroll().X > 0);

        Window.Press(Key.End, ModifierKeys.Control);
        Wait.Until("一番下にある", () => App.GetScroll().Y > 99.9);
        Window.Press(Key.Home, ModifierKeys.Control);
        Wait.UntilEqual((0d, 0d), App.GetScroll, "スクロールの位置");

        var bar = Window.GetBounds("RightVerticalBar");
        Input.Drag(new Point(bar.Left + bar.Width / 2, bar.Top + 6), new Point(bar.Left + bar.Width / 2, bar.Bottom - 2));
        Wait.Until("つまみで一番下まで動いている", () => App.GetScroll().Y > 99.9);
    }
}
