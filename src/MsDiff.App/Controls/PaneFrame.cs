using System.Windows;
using System.Windows.Media;
using MsDiff.App.Rendering;
using MsDiff.App.Styles;

namespace MsDiff.App.Controls;

/// <summary>表示領域の角を丸め、枠を付ける。内容の上に重ねて描くので、内容の描き方には影響しない。</summary>
public sealed class PaneFrame : FrameworkElement
{
    public PaneFrame() => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext context)
    {
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var thickness = Math.Max(1, Math.Round(pixelsPerDip)) / pixelsPerDip; // ほかの部品の枠と同じ太さで、ピクセルに揃える
        if (ActualWidth <= thickness || ActualHeight <= thickness) return;
        var radius = FluentStyles.MediumRadius.TopLeft;
        var frame = new RectangleGeometry(new Rect(thickness / 2, thickness / 2, ActualWidth - thickness, ActualHeight - thickness), radius, radius);

        // 角の外側だけを、地の色で塗る
        context.DrawGeometry(WpfDrawSurface.GetBrush(Theme.Canvas), null, new GeometryGroup { Children = { new RectangleGeometry(new Rect(RenderSize)), frame } });
        context.DrawGeometry(null, new Pen(WpfDrawSurface.GetBrush(FluentColors.NeutralStroke1), thickness), frame);
    }
}
