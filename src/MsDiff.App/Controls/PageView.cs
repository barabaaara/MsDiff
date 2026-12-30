using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MsDiff.App.FullView;
using MsDiff.App.Rendering;
using MsDiff.Core.Model;

namespace MsDiff.App.Controls;

/// <summary>WordとPowerPointのページを、開いたときと同じ見た目で並べて描く（実物表示）。</summary>
public sealed class PageView : CompareView
{
    private readonly WpfDrawSurface _surface = new();
    private FullViewContent? _content;
    private PageImages? _images;
    private PageLayout? _layout;
    private PagePainter? _painter;
    private double _shift;

    /// <summary>最後に移動した行と、そのときのスクロール位置。</summary>
    private (int Row, double ScrollY)? _moved;

    private PageComparison? Pages => _content?.Pages;

    public override IComparedSection? Section => Pages?.Document;
    public override bool HasLayout => _layout is not null;
    public override bool HasHorizontalBar => Zoom > 1;
    public override Size ContentSize => new(_layout?.ContentWidth ?? 0, _layout?.ContentHeight ?? 0);
    public override double LineStep => 32;

    /// <summary>Wordでは段落の増減でページがずれるため、差分へ移動したときに左右を合わせ、その差を保って動かす。</summary>
    protected override double Shift => _shift;

    protected override bool NeedsLayout => _content is not null; // 表示領域の幅に合わせて、ページの大きさが変わる

    public override string StatusText
    {
        get
        {
            if (_layout is null) return base.StatusText;
            var (left, right) = (_layout.FindRow(GetMiddle(Side.Left)) + 1, _layout.FindRow(GetMiddle(Side.Right)) + 1);
            return $"{base.StatusText} {left}ページと{right}ページ{(_images?.IsPending == true ? "（描画中）" : "")}";
        }
    }

    private double GetMiddle(Side side) => GetScrollY(side) + Viewport.Height / 2;

    /// <summary>現在の差分を代表する段落やセル。詳細欄に出す。</summary>
    public override CellRange? Selection
    {
        get
        {
            if (Pages is null || CurrentIndex < 0) return null;
            var difference = Pages.Document.Differences[CurrentIndex];
            var (side, cell) = Pages.Document.GetTarget(difference);
            return CellRange.Between(side, (difference.StartRow, cell), (difference.StartRow, cell));
        }
    }

    /// <summary>現在の差分が、実物表示に出ていないか。</summary>
    public bool IsCurrentHidden => Pages is not null && CurrentIndex >= 0 && !Pages.IsShown(CurrentIndex);

    public void Show(FullViewContent content)
    {
        Close();
        _content = content;
        _images = new PageImages(content);
        _images.Updated += OnImageUpdated;
        Reset();
    }

    /// <summary>描いた画像を捨てる。簡易表示に戻っている間、メモリを使わないようにする。</summary>
    public void ReleaseImages() => _images?.Clear();

    public override void Clear()
    {
        Close();
        Reset();
    }

    private void Close()
    {
        if (_images is not null) _images.Updated -= OnImageUpdated;
        _images?.Close();
        (_images, _content) = (null, null);
    }

    private void OnImageUpdated() => InvalidateVisual();

    protected override void Reset()
    {
        _shift = 0;
        _moved = null;
        base.Reset();
    }

    // ---- 配置 ----

    protected override void CreateLayout()
    {
        var (left, right) = (Panes.LeftPane.Width, Panes.RightPane.Width);
        var canDraw = Pages is not null && left > 0 && right > 0;
        _layout = canDraw ? new PageLayout(Pages!, left, right, Zoom, PixelsPerDip) : null;
        _painter = canDraw ? new PagePainter(Pages!, _layout!, PixelsPerDip) : null;
    }

    protected override Func<(double X, double Y)> SavePosition()
    {
        if (_layout is not { } before) return () => (0, 0);
        var row = before.FindRow(ScrollY);
        var (offset, shift, x) = ((ScrollY - before.GetTop(row)) / before.Scale, _shift / before.Scale, ScrollX / before.Scale);
        return () =>
        {
            if (_layout is not { } after) return (0, 0);
            _shift = Snap(shift * after.Scale);
            return (x * after.Scale, after.GetTop(row) + offset * after.Scale);
        };
    }

    protected override BarMark[] CreateVerticalMarks(Side side) => _layout!.CreateMarks(side);

    protected override Box GetBody(Box pane) => pane;

    // ---- 移動 ----

    public override int ActiveRow
    {
        get
        {
            if (_layout is null || Pages is not { Rows.Length: > 0 } pages) return 0;
            if (_moved is { } moved && moved.ScrollY == ScrollY) return moved.Row; // 移動した後で動かしていなければ、その場所を見ている
            return pages.IsAligned ? pages.Document.Slides[_layout.FindRow(ScrollY + LineStep)].FirstRow : _layout.EstimateRow(ScrollY);
        }
    }

    public override void GoTo(int index)
    {
        if (_layout is null || Section is not { } section || index < 0 || index >= section.Differences.Length) return;
        CurrentIndex = index;
        MoveTo(index);
        Pin(section.Differences[index].StartRow);
    }

    /// <summary>移動した場所を覚え、スライドの一覧などに伝える。</summary>
    private void Pin(int row)
    {
        _moved = (row, ScrollY);
        OnViewChanged();
    }

    /// <summary>差分の位置を、左右の同じ高さに出す。</summary>
    private void MoveTo(int index)
    {
        var (left, right) = (_layout!.GetY(Side.Left, index), _layout.GetY(Side.Right, index));
        if ((left ?? right) is null) return; // 位置の分からない差分では、詳細欄だけを変える

        if (left is not null && right is not null && !Pages!.IsAligned) _shift = Snap(right.Value - left.Value);
        var top = left ?? right!.Value - _shift;
        var bottom = Math.Max(GetBottom(Side.Left, index) ?? top, (GetBottom(Side.Right, index) ?? top + _shift) - _shift);
        var isVisible = top >= ScrollY && Math.Min(bottom, top + Viewport.Height / 2) <= ScrollY + Viewport.Height;
        ScrollTo(GetTargetX(index), isVisible ? ScrollY : top - Viewport.Height / 3);
    }

    private double? GetBottom(Side side, int index) => Pages!.GetSide(side).Marks[index] is { } mark ? _layout!.GetY(side, mark.End) : null;

    /// <summary>横にはみ出しているときに、差分が見える位置。</summary>
    private double GetTargetX(int index)
    {
        if (_layout!.ContentWidth == 0) return 0;
        var side = Pages!.Right.Marks[index] is not null ? Side.Right : Side.Left;
        if (Pages.GetSide(side).Marks[index] is not { } mark) return ScrollX;
        var box = _layout.GetBox(side, mark.Boxes[0]);
        return box.X >= ScrollX && Math.Min(box.Right, box.X + Viewport.Width / 2) <= ScrollX + Viewport.Width ? ScrollX : box.X - Viewport.Width / 4;
    }

    public override void GoToRows(int first, int count)
    {
        if (_layout is null || Pages is not { } pages) return;
        CurrentIndex = Array.FindIndex(pages.Document.Differences, d => d.StartRow >= first && d.StartRow < first + count);
        ScrollTo(ScrollX, _layout.GetTop(pages.FindSlide(first)) - _layout.GetTop(0)); // ページの上の余白から見せる
        Pin(first);
    }

    public override void ShowRow(int row)
    {
        if (_layout is null || Pages is not { } pages) return;
        ScrollTo(ScrollX, pages.IsAligned ? _layout.GetTop(pages.FindSlide(row)) - _layout.GetTop(0) : _layout.EstimateY(row));
    }

    // ---- 描画 ----

    protected override void OnViewChanged()
    {
        if (_painter is not null && _layout is not null && IsVisible)
        {
            // 見えているページを先に、その前後のページを後に描く
            var viewport = Viewport.Height;
            var wanted = new[] { 0, viewport }.SelectMany(extra => new[] { Side.Left, Side.Right }.SelectMany(side => FindPages(side, extra))).Distinct();
            _images?.Request([.. wanted]);
        }

        base.OnViewChanged();
    }

    private IEnumerable<PageRequest> FindPages(Side side, double extra)
    {
        var pane = side == Side.Left ? Panes.LeftPane : Panes.RightPane;
        return _painter!.FindPages(side, pane, ScrollX, GetScrollY(side), extra).Select(p =>
            new PageRequest(side, p.Page, Math.Max(1, (int)Math.Round(p.Box.Width * PixelsPerDip)), Math.Max(1, (int)Math.Round(p.Box.Height * PixelsPerDip)), _layout!.Scale * PixelsPerDip));
    }

    protected override void Draw(DrawingContext context, PaneLayout panes)
    {
        _surface.Begin(context, PixelsPerDip);
        foreach (var (side, pane) in new[] { (Side.Left, panes.LeftPane), (Side.Right, panes.RightPane) })
        {
            _painter!.Draw(_surface, side, pane, ScrollX, GetScrollY(side), CurrentIndex, (page, box) =>
            {
                if (_images?.Get(side, page) is { } image) context.DrawImage(image, new Rect(box.X, box.Y, box.Width, box.Height));
            });
        }
    }

    // ---- 操作 ----

    /// <summary>色の付いた部分を押すと、その差分を現在の差分にする。</summary>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
        if (_painter is null) return;
        var point = e.GetPosition(this);
        foreach (var (side, pane) in new[] { (Side.Left, Panes.LeftPane), (Side.Right, Panes.RightPane) })
        {
            if (!pane.Contains(point.X, point.Y)) continue;
            var index = _painter.HitTest(side, point.X - pane.X + ScrollX, point.Y - pane.Y + GetScrollY(side));
            if (index < 0) return;
            CurrentIndex = index;
            Pin(Pages!.Document.Differences[index].StartRow);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Home && (!HasHorizontalBar || Keyboard.Modifiers == ModifierKeys.Control)) _shift = 0; // 先頭では、同じ番号のページを並べる
        base.OnKeyDown(e);
    }

    /// <summary>ページは画像なので、写す文字がない。文字は、詳細欄から写せる。</summary>
    public override string? CreateSelectedText() => null;
}
