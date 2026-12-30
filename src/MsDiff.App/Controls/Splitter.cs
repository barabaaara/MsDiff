using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using MsDiff.App.Rendering;
using MsDiff.App.Styles;
using static MsDiff.App.Styles.TemplateExtensions;

namespace MsDiff.App.Controls;

/// <summary>領域の境目。マウスでつかんで動かせる。普段は何も描かず、マウスを重ねたときに中央の線を出す。</summary>
public sealed class Splitter : Thumb
{
    private static readonly ControlTemplate LineTemplate = new FrameworkElementFactory(typeof(Border)).With(Border.BackgroundProperty, FluentColors.SubtleBackground)
        .Containing(new FrameworkElementFactory(typeof(Border), "Line").With(MarginProperty, new Thickness(3)).With(Border.CornerRadiusProperty, new CornerRadius(1)))
        .ToTemplate(typeof(Thumb), When(IsMouseOverProperty, true, ("Line", Border.BackgroundProperty, FluentColors.NeutralStroke1Pressed)),
            When(IsDraggingProperty, true, ("Line", Border.BackgroundProperty, FluentColors.CompoundBrandStroke)));

    public Splitter()
    {
        Template = LineTemplate;
        Focusable = false;
    }
}
