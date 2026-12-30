using System.Windows;
using System.Windows.Input;
using MsDiff.App.Rendering;

namespace MsDiff.UiTests;

/// <summary>Wordの比較の、差分の表示と操作。</summary>
[TestClass]
public sealed class DocumentTests : UiTest
{
    private const int DifferenceCount = 6;

    [TestInitialize]
    public void OpenDocuments() => OpenAndCompare(TestData.CreateDocuments(Files));

    [TestMethod]
    public void 段落と表の差分に色を付け線をピクセルに揃える()
    {
        Assert.AreEqual("差分 6件　　変更 4・追加 1・削除 1", Window.GetText("Summary"));
        Assert.IsFalse(Window.IsVisible("Sheets"), "シートの見出しは出さない");
        Assert.IsFalse(Window.IsVisible("LeftHorizontalBar"), "幅に合わせて折り返すので、横にはスクロールしない");

        var colors = DifferenceColors.From(DifferenceColors.Default);
        var (left, right) = (App.GetPane(isLeft: true), App.GetPane(isLeft: false));
        var image = Wait.For("左右の違う文字とセルに色が付いている", () => Window.Capture() is var captured
            && new[] { left, right }.All(p => captured.Count(colors.Strong, p) > 200 && captured.Count(colors.Pale, p) > 1000) ? captured : null);
        Assert.IsGreaterThan(1000, image.Count(Theme.Filler, left), "左にない表の行");
        foreach (var bar in new[] { "LeftVerticalBar", "RightVerticalBar" })
            Assert.IsGreaterThan(20, image.Count(colors.Strong, Window.GetBounds(bar)), $"{bar}の印");

        // 位置に端数があると、線が2つのピクセルににじんで本来の色にならず、文字もぼやける
        foreach (var pane in new[] { left, right })
        {
            var points = image.Find(Theme.TableLine, pane).ToArray();
            Assert.IsGreaterThanOrEqualTo(4, points.GroupBy(p => p.Y).Count(g => g.Count() > pane.Width / 2), "表の横の線");
            Assert.IsGreaterThanOrEqualTo(3, points.GroupBy(p => p.X).Count(g => g.Count() > 40), "表の縦の線");
        }
    }

    [TestMethod]
    public void 差分を順に移動し詳細欄に全文と違う文字を出す()
    {
        MoveTo(1, "左（段落）", "右（段落）");
        Assert.AreEqual(TestData.ChangedParagraph.Left, Window.GetText("LeftDetail"));
        Assert.AreEqual(TestData.ChangedParagraph.Right, Window.GetText("RightDetail"));
        Wait.Until("違う文字に色が付いている", () => new[] { "LeftDetail", "RightDetail" }.All(n => Window.Capture().Count(DifferenceColors.Default, Window.GetBounds(n)) > 50));

        MoveTo(2, "左（表の3列目）", "右（表の3列目）");
        MoveTo(3, "左　対応する箇所なし", "右（表の1列目）");
        MoveTo(4, "左（図形の中の段落）", "右（図形の中の段落）");
        MoveTo(5, "左（段落）", "右　対応する箇所なし");
        Assert.IsGreaterThan(0, App.GetScroll().Y, "縦の位置");
        MoveTo(6, "左（段落）", "右（段落）");
        Assert.AreEqual("第1版", Window.GetText("LeftDetail"));
        Assert.IsFalse(Window.IsEnabled("NextDifference"), "最後の差分では「次の差分」を押せない");

        void MoveTo(int number, string left, string right)
        {
            Window.Press(Key.Down, ModifierKeys.Alt);
            WaitForDifference(number);
            Assert.AreEqual((left, right), (Window.GetText("LeftDetailTitle"), Window.GetText("RightDetailTitle")), $"{number}番目の差分の詳細");
        }
    }

    private void WaitForDifference(int number) =>
        Wait.Until($"{number}番目の差分を表示している", () => Window.GetText("Summary").StartsWith($"差分 {number} / {DifferenceCount}"));

    [TestMethod]
    public void 自動の段落番号を灰色で出し番号のずれは差分にしない()
    {
        OpenAndCompare(TestData.CreateNumberedDocuments(Files));
        Assert.AreEqual("差分 1件　　変更 0・追加 1・削除 0", Window.GetText("Summary"));

        // 数字は線が細く、本来の色のままのピクセルがないことがあるので、「■」の色で確かめる
        Wait.Until("左右に灰色の記号が出ている", () => Window.Capture() is var image
            && new[] { true, false }.All(isLeft => image.Count(Theme.NumberText, App.GetPane(isLeft)) > 20));
        Window.Press(Key.Down, ModifierKeys.Alt);
        Wait.UntilEqual("右 2.（段落）", () => Window.GetText("RightDetailTitle"), "右の詳細欄の題名");
        Assert.AreEqual("前提", Window.GetText("RightDetail"), "番号は、比べる文字に含めない");
    }

    [TestMethod]
    public void 並べ方と拡大率を変えても見ていた差分が画面に残る()
    {
        Window.Press(Key.Up, ModifierKeys.Alt); // 差分を選んでいないときは、最後の差分へ移動する
        WaitForDifference(6);
        Window.Press(Key.Up, ModifierKeys.Alt);
        WaitForDifference(5);
        CheckCurrentIsVisible("移動した直後");

        Window.Click("Stacked");
        Wait.Until("上下に並んでいる", () => App.GetPane(isLeft: false).Top > App.GetPane(isLeft: true).Bottom);
        CheckCurrentIsVisible("上下に並べた後");
        Window.Click("SideBySide");
        Wait.Until("左右に並んでいる", () => App.GetPane(isLeft: false).Left > App.GetPane(isLeft: true).Right);
        CheckCurrentIsVisible("左右に戻した後");

        Input.Wheel(UiWindow.GetCenter(App.GetPane(isLeft: true)), 2, ModifierKeys.Control);
        Wait.UntilEqual("拡大率 125%", () => Window.GetStatus("Document"), "文書の状態");
        CheckCurrentIsVisible("拡大した後");

        void CheckCurrentIsVisible(string timing) => Wait.Until($"{timing}に、現在の差分の枠が見えている", () => Window.Capture().Count(Theme.Current, App.GetPane(isLeft: true)) > 200);
    }

    [TestMethod]
    public void 印を押すと差分へ移動し押した場所の文字をコピーできる()
    {
        var marks = Wait.For("印が出ている", () => Window.Capture().Find(DifferenceColors.Default, Window.GetBounds("RightVerticalBar")).ToArray() is { Length: > 0 } m ? m : null);
        Window.Click(marks[^1]); // 一番下の印
        WaitForDifference(6);
        Window.Press(Key.Home);
        Wait.Until("先頭に戻っている", () => App.GetScroll().Y == 0);

        // 先頭の見出しを押す
        Window.Click(App.GetPane(isLeft: true).TopLeft + new Vector(60, 25));
        Wait.UntilEqual("左（見出し1）", () => Window.GetText("LeftDetailTitle"), "詳細欄の題名");
        Assert.AreEqual("取込処理の設計", CopySelection());

        // 全体を選ぶと、表のセルはタブ、段落は改行で区切る
        Window.Press(Key.A, ModifierKeys.Control);
        var lines = CopySelection().Split("\r\n");
        CollectionAssert.AreEqual(new[] { "取込処理の設計", TestData.ChangedParagraph.Left, "入力項目", "番号\t項目\t必須", "1\t処理日\t○" }, lines[..5]);
        Assert.AreEqual("第1版", lines[^1]);
    }

    private string CopySelection()
    {
        ClipboardText.Clear();
        Window.Press(Key.C, ModifierKeys.Control);
        return Wait.For("クリップボードに文字が入っている", () => ClipboardText.Get() is { Length: > 0 } text ? text : null);
    }

    [TestMethod]
    public void 読み直すと位置を保ちExcelの比較にも切り替えられる()
    {
        Window.Press(Key.End);
        Wait.Until("一番下にある", () => App.GetScroll().Y > 99.9);
        App.Compare(() => Window.Press(Key.F5));
        Assert.IsGreaterThan(99.9, App.GetScroll().Y, "読み直した後の位置");

        var (left, right) = TestData.CreateSample(Files);
        SetFiles(left, right);
        Assert.StartsWith("差分 4件", Window.GetText("Summary"));
        Assert.IsTrue(Window.IsVisible("Sheets") && Window.IsVisible("LeftHorizontalBar"));
        Assert.AreEqual("Table", App.ViewName);

        SetFiles(Files.GetPath("左.docx"), Files.GetPath("右.docx"));
        Assert.StartsWith("差分 6件", Window.GetText("Summary"));
        Assert.IsFalse(Window.IsVisible("Sheets") || Window.IsVisible("LeftHorizontalBar"));
        Assert.AreEqual("Document", App.ViewName);
        Wait.Until("差分に色が付いている", () => Window.Capture().Count(DifferenceColors.Default, App.GetPane(isLeft: true)) > 200);

        void SetFiles(string leftPath, string rightPath)
        {
            Window.SetText("LeftPath", leftPath);
            Window.SetText("RightPath", rightPath);
            App.Compare(() => Window.Click("Compare"));
        }
    }
}
