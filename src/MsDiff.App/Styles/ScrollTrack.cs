using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MsDiff.App.Rendering;
using static MsDiff.App.Styles.TemplateExtensions;

namespace MsDiff.App.Styles;

/// <summary>細いスクロールバーの中身。矢印のボタンは置かず、つまみは、マウスを重ねたときに太くする。</summary>
internal sealed class ScrollTrack : Track
{
    private static readonly ControlTemplate EmptyTemplate = new FrameworkElementFactory(typeof(Border)).With(Border.BackgroundProperty, FluentColors.SubtleBackground).ToTemplate(typeof(RepeatButton));

    private static readonly ControlTemplate ThumbTemplate = new FrameworkElementFactory(typeof(Border)).With(Border.BackgroundProperty, FluentColors.SubtleBackground)
        .Containing(new FrameworkElementFactory(typeof(Border), "Bar").With(FrameworkElement.MarginProperty, new Thickness(4)).With(Border.CornerRadiusProperty, new CornerRadius(2)).With(Border.BackgroundProperty, FluentColors.ScrollbarOverlay))
        .ToTemplate(typeof(Thumb), When(UIElement.IsMouseOverProperty, true, ("Bar", FrameworkElement.MarginProperty, new Thickness(2)), ("Bar", Border.CornerRadiusProperty, new CornerRadius(4))),
            When(Thumb.IsDraggingProperty, true, ("Bar", FrameworkElement.MarginProperty, new Thickness(2)), ("Bar", Border.CornerRadiusProperty, new CornerRadius(4))));

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        var isVertical = Orientation == Orientation.Vertical;
        DecreaseRepeatButton = new RepeatButton { Template = EmptyTemplate, Focusable = false, Command = isVertical ? ScrollBar.PageUpCommand : ScrollBar.PageLeftCommand };
        IncreaseRepeatButton = new RepeatButton { Template = EmptyTemplate, Focusable = false, Command = isVertical ? ScrollBar.PageDownCommand : ScrollBar.PageRightCommand };
        Thumb = new Thumb { Template = ThumbTemplate, Focusable = false };
    }
}
