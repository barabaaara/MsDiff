using System.Windows;
using System.Windows.Controls;

namespace MsDiff.App.Controls;

/// <summary>
/// ツールバーの並べ方。1行に並べ、折り返さない。
/// 幅が足りないときは、大事でないボタンから順に文字を隠し、アイコンだけにする。
/// </summary>
/// <param name="space">この部品より後ろを右端に寄せるための、間に空ける部品。</param>
/// <param name="shrinkOrder">文字を隠す順番。1つの組のボタンは、まとめて隠す。</param>
public sealed class ToolPanel(UIElement space, IReadOnlyList<UIElement[]> shrinkOrder) : Panel
{
    /// <summary>アイコンだけにしたときの、ボタンの幅。</summary>
    private const double IconButtonWidth = 32;

    protected override Size MeasureOverride(Size availableSize)
    {
        var unlimited = new Size(double.PositiveInfinity, availableSize.Height);
        foreach (UIElement child in InternalChildren) child.Measure(unlimited);
        foreach (var group in shrinkOrder)
        {
            if (GetWidth() <= availableSize.Width) break;
            foreach (var button in group) button.Measure(unlimited with { Width = IconButtonWidth + GetMargin(button) }); // 入りきらない文字は、切り取られて見えなくなる
        }

        return new Size(Math.Min(GetWidth(), availableSize.Width), InternalChildren.Cast<UIElement>().Max(c => c.DesiredSize.Height));
    }

    private double GetWidth() => InternalChildren.Cast<UIElement>().Sum(c => c.DesiredSize.Width);

    private static double GetMargin(UIElement element) => element is FrameworkElement { Margin: var margin } ? margin.Left + margin.Right : 0;

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0.0;
        var rest = Math.Max(0, finalSize.Width - GetWidth());
        foreach (UIElement child in InternalChildren)
        {
            var width = child.DesiredSize.Width + (child == space ? rest : 0);
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width;
        }

        return finalSize;
    }
}
