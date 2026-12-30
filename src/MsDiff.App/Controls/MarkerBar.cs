using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MsDiff.App.Rendering;

namespace MsDiff.App.Controls;

/// <summary>差分の位置に印が付いたスクロールバー。</summary>
public sealed class MarkerBar(Orientation orientation) : FrameworkElement
{
    private double _content;
    private double _viewport;
    private IReadOnlyList<BarMark> _marks = [];
    private BarLayout? _layout;
    private double _offset;

    /// <summary>つまみをつかんだ位置（つまみの端からの距離）。つかんでいなければnull。</summary>
    private double? _grip;
    private bool _moved;

    /// <summary>つまみが動いた。値は新しいスクロール量。</summary>
    public event Action<double>? Scrolled;

    /// <summary>印が押された。値は差分の番号。</summary>
    public event Action<int>? MarkPressed;

    private bool IsVertical => orientation == Orientation.Vertical;

    private BarLayout Layout => _layout ??= new BarLayout(IsVertical ? ActualHeight : ActualWidth, _content, _viewport, _marks);

    public double Offset
    {
        get => _offset;
        set
        {
            if (_offset == value) return;
            _offset = value;
            InvalidateVisual();
        }
    }

    public void Update(double content, double viewport, IReadOnlyList<BarMark> marks)
    {
        if (_content == content && _viewport == viewport && ReferenceEquals(_marks, marks)) return;
        (_content, _viewport, _marks, _layout) = (content, viewport, marks, null);
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new MarkerBarAutomationPeer(this);

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _layout = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        context.DrawRectangle(WpfDrawSurface.GetBrush(Theme.BarTrack), null, new Rect(0, 0, ActualWidth, ActualHeight));
        foreach (var run in Layout.Runs)
        {
            var box = Place(run.Start, run.Length, 2);
            context.DrawRectangle(WpfDrawSurface.GetBrush(run.IsStrong ? Theme.Difference.MarkOutline : Theme.Difference.WeakMark), null, box);
            box.Inflate(-0.5, -0.5);
            context.DrawRectangle(WpfDrawSurface.GetBrush(run.IsStrong ? Theme.Difference.Strong : Theme.Difference.WeakMark), null, box);
        }

        if (Layout.MaxOffset > 0)
        {
            // 普段は細くして下の印を見せ、マウスを重ねたときに太くする
            var inset = IsMouseOver || _grip is not null ? 3 : 5;
            var thumb = Place(Layout.GetThumbStart(_offset), Layout.ThumbLength, inset);
            var radius = Math.Min(thumb.Width, thumb.Height) / 2;
            context.DrawRoundedRectangle(WpfDrawSurface.GetBrush(Theme.BarThumb), null, thumb, radius, radius);
        }
    }

    private Rect Place(double start, double length, double inset) => IsVertical
        ? new Rect(inset, start, Math.Max(0, ActualWidth - inset * 2), Math.Max(1, length))
        : new Rect(start, inset, Math.Max(1, length), Math.Max(0, ActualHeight - inset * 2));

    private double GetPosition(MouseEventArgs e) => IsVertical ? e.GetPosition(this).Y : e.GetPosition(this).X;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        var position = GetPosition(e);
        var thumb = Layout.GetThumbStart(_offset);
        var onThumb = Layout.MaxOffset > 0 && position >= thumb && position <= thumb + Layout.ThumbLength;
        if (!onThumb && Layout.HitTest(position) is >= 0 and var target)
        {
            MarkPressed?.Invoke(target);
            return;
        }

        if (Layout.MaxOffset == 0)
        {
            if (Layout.HitTest(position) is >= 0 and var mark) MarkPressed?.Invoke(mark);
            return;
        }

        // つまみの外を押したら、つまみの中央をそこへ動かしてからつかむ
        _grip = onThumb ? position - thumb : Layout.ThumbLength / 2;
        _moved = !onThumb;
        CaptureMouse();
        if (!onThumb) Scrolled?.Invoke(Layout.GetOffset(position - _grip.Value));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_grip is not { } grip) return;
        var start = GetPosition(e) - grip;
        if (!_moved && Math.Abs(start - Layout.GetThumbStart(_offset)) < 2) return;
        _moved = true;
        Scrolled?.Invoke(Layout.GetOffset(start));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_grip is null) return;
        var clicked = !_moved;
        ReleaseMouseCapture();

        // つまみの下に隠れた印を、動かさずに押したとき
        if (clicked && Layout.HitTest(GetPosition(e)) is >= 0 and var target) MarkPressed?.Invoke(target);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        _grip = null;
        InvalidateVisual();
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();

    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
}
