using System.Windows;
using System.Windows.Input;
using MsDiff.App.Rendering;

namespace MsDiff.UiTests;

/// <summary>PowerPointの比較の、差分の表示とスライドの一覧。</summary>
[TestClass]
public sealed class SlideTests : UiTest
{
    private const int DifferenceCount = 6;

    [TestInitialize]
    public void OpenSlides() => OpenAndCompare(TestData.CreateSlides(Files));

    [TestMethod]
    public void 差分に色を付けスライドの一覧に印を付ける()
    {
        Assert.AreEqual("差分 6件　　変更 4・追加 1・削除 1", Window.GetText("Summary"));
        Assert.IsFalse(Window.IsVisible("Sheets") || Window.IsVisible("LeftHorizontalBar"));
        CollectionAssert.AreEqual(new[] { "1 備品予約の説明", "2 目的", "3 処理の流れ", "4 取消の手順", "5 画面の説明 1", "6 画面の説明 2", "7 画面の説明 3", "8 画面の説明 4", "9 画面の説明 5", "10 画面の説明 6",
            "10 以前の手順（非表示）", "11 まとめ" }, App.Slides.Select(s => s.Current.Name).ToArray());

        // 印は、差分のあるスライドの行だけに付く
        var image = Wait.For("一覧に印が出ている", () => Window.Capture() is var captured && captured.Count(DifferenceColors.Default, Window.GetBounds("Slides")) > 50 ? captured : null);
        CollectionAssert.AreEqual(new[] { "3 処理の流れ", "4 取消の手順", "10 以前の手順（非表示）", "11 まとめ" },
            App.Slides.Where(s => image.Count(DifferenceColors.Default, s.Current.BoundingRectangle) > 20).Select(s => s.Current.Name).ToArray());

        App.ClickSlide("3 処理の流れ");
        var colors = DifferenceColors.From(DifferenceColors.Default);
        Wait.Until("左右の違う文字とセルに色が付いている", () => Window.Capture() is var captured
            && new[] { true, false }.All(isLeft => captured.Count(colors.Strong, App.GetPane(isLeft)) > 200 && captured.Count(colors.Pale, App.GetPane(isLeft)) > 1000));
    }

    [TestMethod]
    public void 差分を順に移動し詳細欄にスライドと図形の名前を出す()
    {
        MoveTo(1, "左 スライド 3［四角形 2］", "右 スライド 3［四角形 2］", "3 処理の流れ");
        Assert.AreEqual("1時間単位で調べる", Window.GetText("LeftDetail"));
        Assert.AreEqual("30分単位で調べる", Window.GetText("RightDetail"));
        MoveTo(2, "左 スライド 3［表 3］（表の2列目）", "右 スライド 3［表 3］（表の2列目）", "3 処理の流れ");
        MoveTo(3, "左 スライド 3［ノート］", "右 スライド 3［ノート］", "3 処理の流れ");
        MoveTo(4, "左　対応する箇所なし", "右 スライド 4（タイトル）", "4 取消の手順");
        MoveTo(5, "左 スライド 10（タイトル）", "右　対応する箇所なし", "10 以前の手順（非表示）");
        MoveTo(6, "左 スライド 11［本文 2］", "右 スライド 11［本文 2］", "11 まとめ");

        void MoveTo(int number, string left, string right, string slide)
        {
            Window.Press(Key.Down, ModifierKeys.Alt);
            WaitForDifference(number);
            Assert.AreEqual((left, right), (Window.GetText("LeftDetailTitle"), Window.GetText("RightDetailTitle")), $"{number}番目の差分の詳細");
            Assert.AreEqual(slide, App.SelectedSlide, $"{number}番目の差分のスライド");
        }
    }

    private void WaitForDifference(int number) =>
        Wait.Until($"{number}番目の差分を表示している", () => Window.GetText("Summary").StartsWith($"差分 {number} / {DifferenceCount}"));

    [TestMethod]
    public void スライドの一覧を押すと移動しスクロールすると選択が変わる()
    {
        Wait.UntilEqual("1 備品予約の説明", () => App.SelectedSlide, "最初に選ばれているスライド");

        // 差分のあるスライドでは、最初の差分を選ぶ
        App.ClickSlide("4 取消の手順");
        WaitForDifference(4);
        Assert.AreEqual("4 取消の手順", App.SelectedSlide);

        // 差分のないスライドでも、先頭へ移動する
        App.ClickSlide("7 画面の説明 3");
        Wait.UntilEqual("右 スライド 7（タイトル）", () => Window.GetText("RightDetailTitle"), "右の詳細欄の題名");
        Assert.AreEqual("左 スライド 6（タイトル）", Window.GetText("LeftDetailTitle"));
        Assert.AreEqual("7 画面の説明 3", App.SelectedSlide);
        var y = App.GetScroll().Y;
        Assert.IsGreaterThan(0, y);

        // 同じスライドをもう一度押すと、動かした後でも先頭に戻る
        Input.Wheel(UiWindow.GetCenter(App.GetPane(isLeft: true)), -1);
        Wait.Until("下へ動いている", () => App.GetScroll().Y > y);
        App.ClickSlide("7 画面の説明 3");
        Wait.UntilEqual(y, () => App.GetScroll().Y, "縦の位置");

        Window.Press(Key.Home);
        Wait.UntilEqual("1 備品予約の説明", () => App.SelectedSlide, "先頭に戻ったときのスライド");
        Window.Press(Key.PageDown, ModifierKeys.Control);
        Wait.UntilEqual("2 目的", () => App.SelectedSlide, "次のスライド");
        Window.Press(Key.PageDown, ModifierKeys.Control);
        Wait.UntilEqual("3 処理の流れ", () => App.SelectedSlide, "その次のスライド");
        Window.Press(Key.PageUp, ModifierKeys.Control);
        Wait.UntilEqual("2 目的", () => App.SelectedSlide, "前のスライド");
    }

    [TestMethod]
    public void 一覧の幅を変えると次の起動に引き継ぎほかの種類では一覧を隠す()
    {
        var width = Window.GetBounds("Slides").Width;
        var splitter = UiWindow.GetCenter(Window.GetBounds("SlideListSplitter"));
        Input.Drag(splitter, splitter + new Vector(60, 0));
        Wait.Until("一覧が広がっている", () => Math.Abs(Window.GetBounds("Slides").Width - width - 60) < 10);
        width = Window.GetBounds("Slides").Width;
        Assert.IsGreaterThanOrEqualTo(Window.GetBounds("Slides").Right, App.GetPane(isLeft: true).Left, "比較の内容は、一覧と重ならない");

        OpenAndCompare((Files.GetPath("左.pptx"), Files.GetPath("右.pptx")));
        Assert.AreEqual(width, Window.GetBounds("Slides").Width, 2);

        var (left, right) = TestData.CreateSample(Files);
        Window.SetText("LeftPath", left);
        Window.SetText("RightPath", right);
        App.Compare(() => Window.Click("Compare"));
        Assert.IsTrue(Window.IsVisible("Sheets"));
        Wait.Until("一覧が隠れている", () => !Window.IsVisible("Slides") && !Window.IsVisible("SlideListSplitter"));
    }
}
