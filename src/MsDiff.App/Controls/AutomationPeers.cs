using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace MsDiff.App.Controls;

/// <summary>自分で描いている比較の内容を、画面読み上げソフトや画面の自動テストから見えるようにする。</summary>
internal sealed class CompareViewAutomationPeer(CompareView view) : FrameworkElementAutomationPeer(view), IScrollProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

    protected override string GetLocalizedControlTypeCore() => "比較の内容";

    protected override string GetItemStatusCore() => view.StatusText;

    public override object GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Scroll && view.HasLayout ? this : base.GetPattern(patternInterface);

    private double MaxX => Math.Max(0, view.ContentSize.Width - view.Viewport.Width);
    private double MaxY => Math.Max(0, view.ContentSize.Height - view.Viewport.Height);

    bool IScrollProvider.HorizontallyScrollable => MaxX > 0;
    bool IScrollProvider.VerticallyScrollable => MaxY > 0;
    double IScrollProvider.HorizontalScrollPercent => MaxX > 0 ? view.ScrollX / MaxX * 100 : ScrollPatternIdentifiers.NoScroll;
    double IScrollProvider.VerticalScrollPercent => MaxY > 0 ? view.ScrollY / MaxY * 100 : ScrollPatternIdentifiers.NoScroll;
    double IScrollProvider.HorizontalViewSize => MaxX > 0 ? view.Viewport.Width / (view.Viewport.Width + MaxX) * 100 : 100;
    double IScrollProvider.VerticalViewSize => MaxY > 0 ? view.Viewport.Height / (view.Viewport.Height + MaxY) * 100 : 100;

    void IScrollProvider.SetScrollPercent(double horizontalPercent, double verticalPercent) => view.ScrollTo(
        horizontalPercent == ScrollPatternIdentifiers.NoScroll ? view.ScrollX : MaxX * horizontalPercent / 100,
        verticalPercent == ScrollPatternIdentifiers.NoScroll ? view.ScrollY : MaxY * verticalPercent / 100);

    void IScrollProvider.Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount) => view.ScrollTo(
        view.ScrollX + GetChange(horizontalAmount, view.Viewport.Width),
        view.ScrollY + GetChange(verticalAmount, view.Viewport.Height));

    private double GetChange(ScrollAmount amount, double page) => amount switch
    {
        ScrollAmount.LargeDecrement => -page,
        ScrollAmount.LargeIncrement => page,
        ScrollAmount.SmallDecrement => -view.LineStep,
        ScrollAmount.SmallIncrement => view.LineStep,
        _ => 0,
    };
}

/// <summary>印付きスクロールバーを、画面の自動テストから見えるようにする。</summary>
internal sealed class MarkerBarAutomationPeer(MarkerBar bar) : FrameworkElementAutomationPeer(bar)
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

    protected override string GetLocalizedControlTypeCore() => "印付きスクロールバー";
}
