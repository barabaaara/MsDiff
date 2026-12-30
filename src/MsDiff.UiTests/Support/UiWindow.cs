using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace MsDiff.UiTests.Support;

/// <summary>1つのウィンドウの中の部品を探して、読み取りや操作をする。部品は、本体が付けた名前（Name）で指定する。</summary>
internal sealed class UiWindow(nint handle)
{
    private readonly AutomationElement _element = AutomationElement.FromHandle(handle);

    public nint Handle => handle;

    public Rect Bounds
    {
        get
        {
            NativeMethods.UsePhysicalPixels();
            NativeMethods.GetWindowRect(handle, out var rect);
            return new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        }
    }

    // ---- 読み取り ----

    public AutomationElement? TryFind(string name) =>
        _element.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, name));

    public AutomationElement? TryFind(ControlType type, AutomationProperty property, string value) => _element.FindFirst(TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, type), new PropertyCondition(property, value)));

    /// <summary>見えている部品を返す。まだ出ていなければ、出るまで待つ。</summary>
    public AutomationElement Find(string name) => Wait.For($"部品「{name}」が見えている", () => IsVisible(name) ? TryFind(name) : null);

    public bool IsVisible(string name) => TryFind(name) is { } element && !element.Current.IsOffscreen && element.Current.BoundingRectangle is { IsEmpty: false, Width: > 0, Height: > 0 };

    public bool IsEnabled(string name) => Find(name).Current.IsEnabled;

    public Rect GetBounds(string name) => Find(name).Current.BoundingRectangle;

    public string GetStatus(string name) => Find(name).Current.ItemStatus;

    public string GetText(string name) => TryFind(name) is { } element ? GetText(element) : "";

    private static string GetText(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value)) return ((ValuePattern)value).Current.Value;
        if (element.TryGetCurrentPattern(TextPattern.Pattern, out var text)) return ((TextPattern)text).DocumentRange.GetText(-1).TrimEnd('\r', '\n');
        return element.Current.Name;
    }

    public ScreenImage Capture() => new(handle);

    // ---- 操作 ----

    public void SetText(string name, string text) => ((ValuePattern)Find(name).GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    /// <summary>選択肢を選ぶ。選択肢は、一覧を開くまで作られない。</summary>
    public void Select(string name, string item)
    {
        var box = Find(name);
        var list = (ExpandCollapsePattern)box.GetCurrentPattern(ExpandCollapsePattern.Pattern);
        list.Expand();
        var choice = Wait.For($"選択肢「{item}」がある", () => box.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, item)));
        while (!choice.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _)) choice = TreeWalker.ControlViewWalker.GetParent(choice);
        ((SelectionItemPattern)choice.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        list.Collapse();
    }

    public void Click(string name)
    {
        Wait.Until($"「{name}」を押せる", () => IsEnabled(name));
        Click(GetCenter(GetBounds(name)));
    }

    public void Click(Point point)
    {
        Activate();
        Input.Click(point);
    }

    public void Press(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        Activate();
        Input.Press(key, modifiers);
    }

    public static Point GetCenter(Rect rect) => new(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);

    /// <summary>入力がこのウィンドウに届くように、前面に出す。</summary>
    public void Activate()
    {
        if (NativeMethods.GetForegroundWindow() == handle) return;
        NativeMethods.SetForegroundWindow(handle);
        Thread.Sleep(50);
        if (NativeMethods.GetForegroundWindow() == handle) return;

        // Windowsは、ほかのプログラムからの前面への移動を断ることがある。そのときは、題名の部分を押して前に出す
        const uint flags = NativeMethods.NoMove | NativeMethods.NoSize | NativeMethods.NoActivate;
        NativeMethods.SetWindowPos(handle, NativeMethods.Topmost, 0, 0, 0, 0, flags);
        var bounds = Bounds;
        Input.Click(new Point(bounds.Left + bounds.Width / 2, bounds.Top + 16));
        NativeMethods.SetWindowPos(handle, NativeMethods.NotTopmost, 0, 0, 0, 0, flags);
        Wait.Until("テストするウィンドウが前面にある", () => NativeMethods.GetForegroundWindow() == handle);
    }
}
