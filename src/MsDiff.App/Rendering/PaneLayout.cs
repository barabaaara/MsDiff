namespace MsDiff.App.Rendering;

public enum SplitDirection
{
    /// <summary>左右に並べる。</summary>
    SideBySide,

    /// <summary>上下に並べる。</summary>
    Stacked,
}

/// <summary>比較領域の中での、2つの表とスクロールバーの位置。</summary>
/// <param name="Splitter">2つの表の境目。動かすと、大きさの割合が変わる。</param>
public sealed record PaneLayout(Box LeftPane, Box RightPane, Box LeftVertical, Box RightVertical, Box LeftHorizontal, Box RightHorizontal, Box Splitter)
{
    private const double DefaultBarSize = 16;
    private const double DefaultGap = 8;

    /// <summary>スクロールバーも含めた、左の領域の全体。</summary>
    public Box LeftArea => GetArea(LeftPane, LeftVertical, LeftHorizontal);

    /// <summary>スクロールバーも含めた、右の領域の全体。</summary>
    public Box RightArea => GetArea(RightPane, RightVertical, RightHorizontal);

    private static Box GetArea(Box pane, Box vertical, Box horizontal) => pane with { Width = vertical.Right - pane.X, Height = horizontal.Bottom - pane.Y };

    /// <param name="ratio">1つ目の表が占める割合。</param>
    /// <param name="pixelsPerDip">画面の拡大率。表の位置に端数が出て文字と線がぼやけないように、画面のピクセルに合わせるために使う。</param>
    /// <param name="hasHorizontalBar">横のスクロールバーを置くか。置かないときは、表がその分だけ高くなる。</param>
    public static PaneLayout Create(double width, double height, SplitDirection direction, double ratio = 0.5, double pixelsPerDip = 1,
        bool hasHorizontalBar = true)
    {
        double Snap(double value) => Math.Round(value * pixelsPerDip) / pixelsPerDip;

        var (gap, barSize) = (Snap(DefaultGap), Snap(DefaultBarSize));
        Box first, second, splitter;
        if (direction == SplitDirection.SideBySide)
        {
            var half = Math.Max(0, Snap((width - gap) * ratio));
            first = new Box(0, 0, half, height);
            second = new Box(half + gap, 0, Math.Max(0, width - half - gap), height);
            splitter = new Box(half, 0, gap, height);
        }
        else
        {
            var half = Math.Max(0, Snap((height - gap) * ratio));
            first = new Box(0, 0, width, half);
            second = new Box(0, half + gap, width, Math.Max(0, height - half - gap));
            splitter = new Box(0, half, width, gap);
        }

        var (leftPane, leftVertical, leftHorizontal) = Divide(first);
        var (rightPane, rightVertical, rightHorizontal) = Divide(second);
        return new PaneLayout(leftPane, rightPane, leftVertical, rightVertical, leftHorizontal, rightHorizontal, splitter);

        (Box Pane, Box Vertical, Box Horizontal) Divide(Box area)
        {
            var paneWidth = Math.Max(0, area.Width - barSize);
            var bottomSize = hasHorizontalBar ? barSize : 0;
            var paneHeight = Math.Max(0, area.Height - bottomSize);
            return (new Box(area.X, area.Y, paneWidth, paneHeight),
                new Box(area.X + paneWidth, area.Y, barSize, paneHeight),
                new Box(area.X, area.Y + paneHeight, paneWidth, bottomSize));
        }
    }
}
