using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>実物表示の片側を描く。差分の色はページの画像に含まれているので、ここでは現在の差分の枠だけを描く。</summary>
public sealed class PagePainter(PageComparison pages, PageLayout layout, double pixelsPerDip)
{
    private const double FrameWidth = 2;

    /// <summary>枠と文字の間。</summary>
    private const double FrameGap = 2;

    /// <summary>見えているページと、その位置を返す。</summary>
    /// <param name="extra">上下にどれだけ余分に含めるか。</param>
    public IEnumerable<(int Page, Box Box)> FindPages(Side side, Box pane, double scrollX, double scrollY, double extra = 0)
    {
        for (var row = layout.FindRow(scrollY - extra); row < pages.Rows.Length && layout.GetTop(row) < scrollY + pane.Height + extra; row++)
        {
            if (pages.Rows[row].GetPage(side) is not (>= 0 and var page)) continue;
            var box = layout.GetPageBox(side, page);
            if (box.Bottom > scrollY - extra) yield return (page, Move(box, pane, scrollX, scrollY));
        }
    }

    /// <param name="drawPage">ページの画像を描く処理。まだ画像ができていなければ、何も描かなくてよい。</param>
    /// <param name="current">現在の差分の番号。なければ-1。</param>
    public void Draw(IDrawSurface surface, Side side, Box pane, double scrollX, double scrollY, int current, Action<int, Box> drawPage)
    {
        surface.PushClip(pane);
        surface.Fill(Theme.Filler, pane);
        var pixel = 1 / pixelsPerDip;
        foreach (var (page, box) in FindPages(side, pane, scrollX, scrollY))
        {
            surface.Fill(Theme.PageBorder, new Box(box.X - pixel, box.Y - pixel, box.Width + pixel * 2, box.Height + pixel * 2));
            surface.Fill(Theme.Background, box);
            drawPage(page, box);
        }

        if (current >= 0 && pages.GetSide(side).Marks[current] is { } mark)
        {
            foreach (var box in mark.Boxes.Select(b => Move(layout.GetBox(side, b), pane, scrollX, scrollY)))
            {
                if (box.Bottom >= pane.Y && box.Y <= pane.Bottom) DrawFrame(surface, box);
            }
        }

        surface.PopClip();
    }

    private static Box Move(Box box, Box pane, double scrollX, double scrollY) => box with { X = pane.X + box.X - scrollX, Y = pane.Y + box.Y - scrollY };

    private void DrawFrame(IDrawSurface surface, Box box)
    {
        double Snap(double value) => Math.Round(value * pixelsPerDip) / pixelsPerDip;

        var (left, top) = (Snap(box.X - FrameGap - FrameWidth), Snap(box.Y - FrameGap - FrameWidth));
        var (right, bottom) = (Snap(box.Right + FrameGap + FrameWidth), Snap(box.Bottom + FrameGap + FrameWidth));
        surface.Fill(Theme.Current, new Box(left, top, right - left, FrameWidth));
        surface.Fill(Theme.Current, new Box(left, bottom - FrameWidth, right - left, FrameWidth));
        surface.Fill(Theme.Current, new Box(left, top, FrameWidth, bottom - top));
        surface.Fill(Theme.Current, new Box(right - FrameWidth, top, FrameWidth, bottom - top));
    }

    /// <summary>押された位置にある差分の番号。なければ-1。</summary>
    /// <param name="x">内容の左上からの距離。</param>
    public int HitTest(Side side, double x, double y)
    {
        var marks = pages.GetSide(side).Marks;
        for (var i = 0; i < marks.Length; i++)
        {
            if (marks[i] is { } mark && mark.Boxes.Any(b => layout.GetBox(side, b).Contains(x, y))) return i;
        }

        return -1;
    }
}
