using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using MsDiff.App.Controls;
using MsDiff.App.Rendering;

namespace MsDiff.App.Styles;

/// <summary>アイコンを1つ描く。色は、周りの文字の色に合わせる。</summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty ShapeProperty =
        DependencyProperty.Register(nameof(Shape), typeof(IconShape), typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsFilledProperty =
        DependencyProperty.Register(nameof(IsFilled), typeof(bool), typeof(Icon), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>見た目（テンプレート）の中でも変えられるように、初期値として決める。</summary>
    static Icon()
    {
        WidthProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(20d));
        HeightProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(20d));
        HorizontalAlignmentProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(HorizontalAlignment.Center));
        VerticalAlignmentProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(VerticalAlignment.Center));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Icon), new UIPropertyMetadata(false));
    }

    public IconShape? Shape
    {
        get => (IconShape?)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    /// <summary>選ばれている状態か。塗りつぶした形を、強調する色で描く。</summary>
    public bool IsFilled
    {
        get => (bool)GetValue(IsFilledProperty);
        set => SetValue(IsFilledProperty, value);
    }

    protected override void OnRender(DrawingContext context)
    {
        if (Shape is not { } shape) return;
        var brush = IsFilled && IsEnabled ? WpfDrawSurface.GetBrush(FluentColors.CompoundBrandStroke) : TextElement.GetForeground(this);
        context.PushTransform(new ScaleTransform(ActualWidth / shape.Size, ActualHeight / shape.Size));
        context.DrawGeometry(brush, null, shape.Get(IsFilled));
        context.Pop();
    }
}
