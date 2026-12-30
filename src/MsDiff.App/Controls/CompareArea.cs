using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MsDiff.App.FullView;
using MsDiff.App.Rendering;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Controls;

/// <summary>比較の内容を描くビュー、スクロールバー、左右の境目を並べ、動きを連動させる。</summary>
public sealed class CompareArea : Panel
{
    private readonly GridView _table = new() { Name = "Table" };
    private readonly DocumentView _document = new() { Name = "Document" };
    private readonly PageView _pages = new() { Name = "Pages" };
    private readonly MarkerBar[] _verticalBars = [new(Orientation.Vertical) { Name = "LeftVerticalBar" }, new(Orientation.Vertical) { Name = "RightVerticalBar" }];
    private readonly MarkerBar[] _horizontalBars = [new(Orientation.Horizontal) { Name = "LeftHorizontalBar" }, new(Orientation.Horizontal) { Name = "RightHorizontalBar" }];
    private readonly Splitter _splitter = new() { Name = "PaneSplitter", ToolTip = "動かすと2つの表示の大きさが変わります。ダブルクリックで元に戻ります。" };
    private readonly PaneFrame[] _frames = [new(), new()];
    private FullViewContent? _content;

    public CompareArea()
    {
        View = _table;
        _document.Visibility = _pages.Visibility = Visibility.Hidden; // 大きさは決まるように、場所は取っておく
        foreach (var view in Views)
        {
            Children.Add(view);
            view.ViewChanged += (_, _) => OnViewChanged(view);
            view.ZoomRequested += step => ZoomRequested?.Invoke(step);
        }

        foreach (var side in new[] { Side.Left, Side.Right })
        {
            var bar = _verticalBars[(int)side];
            Children.Add(bar);
            bar.Scrolled += y => View.ScrollTo(side, y);
            bar.MarkPressed += index => View.GoTo(index);
        }

        foreach (var bar in _horizontalBars)
        {
            Children.Add(bar);
            bar.Scrolled += x => View.ScrollTo(x, View.ScrollY);
            bar.MarkPressed += _table.GoToColumn;
        }

        foreach (var frame in _frames) Children.Add(frame);
        Children.Add(_splitter);
        _splitter.DragDelta += (_, e) => MoveSplitter(e);
        _splitter.MouseDoubleClick += (_, _) => SetSplit(View.Direction, 0.5);
        SetSplit(SplitDirection.SideBySide, 0.5);
    }

    /// <summary>表示中のビューの、スクロール位置、内容、選択のどれかが変わった。</summary>
    public event EventHandler? ViewChanged;

    /// <summary>Ctrl + ホイールで、拡大率を変えようとした。値は変化の向き。</summary>
    public event Action<int>? ZoomRequested;

    /// <summary>表示中のビュー。</summary>
    public CompareView View { get; private set; }

    private CompareView[] Views => [_table, _document, _pages];

    /// <summary>実物表示を出しているか。</summary>
    public bool ShowsPages => View == _pages;

    /// <summary>現在の差分が、実物表示に出ていないか。</summary>
    public bool IsCurrentHidden => ShowsPages && _pages.IsCurrentHidden;

    /// <param name="zoom">表と簡易表示の拡大率。</param>
    /// <param name="pageZoom">実物表示の拡大率。</param>
    public void SetZoom(double zoom, double pageZoom)
    {
        (_table.Zoom, _document.Zoom, _pages.Zoom) = (zoom, zoom, pageZoom);
        InvalidateArrange(); // 実物表示では、拡大率によって、横のスクロールバーが要るかが変わる
    }

    public void Show(WorkbookComparison book, SheetComparison sheet, CompareOptions options)
    {
        ClearExcept(_table);
        SwitchTo(_table);
        _table.Show(book, sheet, options);
    }

    public void Show(DocumentComparison document, CompareOptions options)
    {
        ClearExcept(_document);
        SwitchTo(_document);
        _document.Show(document, options);
    }

    /// <summary>簡易表示から実物表示に切り替える。見ていた場所と差分を引き継ぐ。</summary>
    public void ShowPages(FullViewContent content)
    {
        if (_pages.Section is null || !ReferenceEquals(_content, content)) _pages.Show(content);
        _content = content;
        MoveTo(_pages);
    }

    /// <summary>実物表示から簡易表示に戻す。</summary>
    public void ShowSimple()
    {
        if (!ShowsPages) return;
        MoveTo(_document);
        _pages.ReleaseImages();
    }

    private void MoveTo(CompareView view)
    {
        if (View == view) return;
        var (row, index) = (View.ActiveRow, View.CurrentIndex);
        var difference = index >= 0 ? View.Section?.Differences[index] : null;
        SwitchTo(view);
        if (index >= 0) view.GoTo(index);
        if (difference is not { } d || row < d.StartRow || row >= d.StartRow + d.RowCount) view.ShowRow(row); // 現在の差分から離れた場所を見ていたとき
        view.Refresh();
    }

    /// <summary>実物表示を閉じ、使っていたページを手放す。</summary>
    public void ClosePages()
    {
        ShowSimple();
        _pages.Clear();
        _content = null;
    }

    public void Clear() => ClearExcept(null);

    /// <summary>閉じた比較の内容を、メモリに残さない。</summary>
    private void ClearExcept(CompareView? view)
    {
        _content = null;
        foreach (var other in Views.Where(v => v != view)) other.Clear();
    }

    private void SwitchTo(CompareView view)
    {
        if (View == view) return;
        View.Visibility = Visibility.Hidden;
        View = view;
        view.Visibility = Visibility.Visible;
        InvalidateArrange();
    }

    public void SetSplit(SplitDirection direction, double ratio)
    {
        _splitter.Cursor = direction == SplitDirection.SideBySide ? Cursors.SizeWE : Cursors.SizeNS;
        foreach (var view in Views)
        {
            view.SplitRatio = ratio;
            view.Direction = direction;
        }

        InvalidateArrange();
    }

    private void MoveSplitter(DragDeltaEventArgs e)
    {
        var (length, change) = View.Direction == SplitDirection.SideBySide ? (ActualWidth, e.HorizontalChange) : (ActualHeight, e.VerticalChange);
        if (length > 0) SetSplit(View.Direction, View.SplitRatio + change / length);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in Children) child.Measure(availableSize);
        return new Size(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var layout = PaneLayout.Create(finalSize.Width, finalSize.Height, View.Direction, View.SplitRatio, VisualTreeHelper.GetDpi(this).PixelsPerDip, View.HasHorizontalBar);
        foreach (var view in Views) view.Arrange(new Rect(finalSize));
        Place(_verticalBars[0], layout.LeftVertical);
        Place(_verticalBars[1], layout.RightVertical);
        Place(_horizontalBars[0], layout.LeftHorizontal);
        Place(_horizontalBars[1], layout.RightHorizontal);
        Place(_splitter, layout.Splitter);

        // 比べる前は、全体を1つの枠で囲む
        Place(_frames[0], View.HasLayout ? layout.LeftArea : new Box(0, 0, finalSize.Width, finalSize.Height));
        Place(_frames[1], View.HasLayout ? layout.RightArea : default);
        return finalSize;

        static void Place(UIElement element, Box box) => element.Arrange(new Rect(box.X, box.Y, box.Width, box.Height));
    }

    /// <summary>色の設定が変わったときに描き直す。</summary>
    public void Refresh()
    {
        foreach (var bar in _verticalBars.Concat(_horizontalBars)) bar.InvalidateVisual();
        View.Refresh();
    }

    private void OnViewChanged(CompareView view)
    {
        if (view != View) return;
        UpdateBars();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateBars()
    {
        if ((_frames[1].ActualWidth > 0) != View.HasLayout) InvalidateArrange(); // 枠の数を変える
        _splitter.Visibility = View.HasLayout ? Visibility.Visible : Visibility.Hidden;
        foreach (var bar in _verticalBars) bar.Visibility = View.HasLayout ? Visibility.Visible : Visibility.Hidden;
        foreach (var bar in _horizontalBars) bar.Visibility = View.HasLayout && View.HasHorizontalBar ? Visibility.Visible : Visibility.Hidden;

        var (content, viewport) = (View.ContentSize, View.Viewport);
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            _verticalBars[(int)side].Update(content.Height, viewport.Height, View.GetVerticalMarks(side));
            _verticalBars[(int)side].Offset = View.GetScrollY(side);
        }

        foreach (var bar in _horizontalBars)
        {
            bar.Update(content.Width, viewport.Width, View == _table ? _table.HorizontalMarks : []);
            bar.Offset = View.ScrollX;
        }
    }
}
