using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using MsDiff.App.Rendering;
using MsDiff.Core.Model;

namespace MsDiff.App.Controls;

/// <summary>左右2つの内容を、1つの部品でまとめて描くビュー。どの種類の内容でも共通の、スクロールと拡大を受け持つ。</summary>
public abstract class CompareView : FrameworkElement
{
    private const int WheelLines = 3;

    private readonly BarMark[][] _verticalMarks = [[], []];
    private double _zoom = 1;
    private double _splitRatio = 0.5;
    private SplitDirection _direction = SplitDirection.SideBySide;

    protected CompareView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SizeChanged += (_, _) => OnPanesChanged();
    }

    /// <summary>スクロール位置、表示中の内容、選択のどれかが変わった。</summary>
    public event EventHandler? ViewChanged;

    /// <summary>Ctrl + ホイールなどで、拡大率を変えようとした。値は変化の向き。</summary>
    public event Action<int>? ZoomRequested;

    // ---- 表示する内容。派生クラスが決める ----

    /// <summary>表示中の比較結果。表示していなければnull。</summary>
    public abstract IComparedSection? Section { get; }

    /// <summary>位置の計算まで終わり、描ける状態か。</summary>
    public abstract bool HasLayout { get; }

    /// <summary>横にもスクロールするか。</summary>
    public abstract bool HasHorizontalBar { get; }

    /// <summary>内容全体の大きさ。横にスクロールしないときは、幅を0とする。</summary>
    public abstract Size ContentSize { get; }

    /// <summary>矢印キーで動く量。</summary>
    public abstract double LineStep { get; }

    /// <summary>選んだ範囲。何も選んでいなければnull。</summary>
    public abstract CellRange? Selection { get; }

    /// <summary>注目している行（揃えた並びの番号）。</summary>
    public abstract int ActiveRow { get; }

    /// <summary>内容のうち、スクロールする部分。</summary>
    protected abstract Box GetBody(Box pane);

    /// <summary>今の大きさと拡大率に合わせて、位置を計算し直す。</summary>
    protected abstract void CreateLayout();

    /// <summary>左上に見えている場所を覚える。戻り値は、位置を計算し直した後で、同じ場所を求める処理。</summary>
    protected abstract Func<(double X, double Y)> SavePosition();

    /// <summary>左右の表示領域の幅が変わったときに、位置の計算をやり直すか。</summary>
    protected virtual bool NeedsLayout => false;

    /// <summary>縦のスクロールバーに付ける、差分の位置の印を作る。</summary>
    protected abstract BarMark[] CreateVerticalMarks(Side side);

    protected abstract void Draw(DrawingContext context, PaneLayout panes);

    /// <summary>選択範囲を、ほかのソフトに貼り付けられる文字にする。選んでいなければnull。</summary>
    public abstract string? CreateSelectedText();

    /// <summary>差分を選び、見える位置までスクロールする。</summary>
    public abstract void GoTo(int index);

    /// <summary>まとまり（スライドなど）の先頭へ移動する。中に差分があれば、その最初のものを現在の差分にする。</summary>
    public abstract void GoToRows(int first, int count);

    /// <summary>行（揃えた並びの番号）が見える位置へ移動する。差分は選ばない。</summary>
    public abstract void ShowRow(int row);

    /// <summary>内容を消し、メモリを空ける。</summary>
    public abstract void Clear();

    // ---- 表示の状態 ----

    protected double PixelsPerDip { get; private set; } = 1;
    public double ScrollX { get; private set; }

    /// <summary>左の、縦のスクロール位置。</summary>
    public double ScrollY { get; private set; }

    /// <summary>右のスクロール位置から、左のスクロール位置を引いた値。</summary>
    protected virtual double Shift => 0;

    /// <summary>現在の差分の番号。選んでいなければ-1。</summary>
    public int CurrentIndex { get; protected set; } = -1;

    /// <summary>画面読み上げソフトと画面の自動テストに伝える、表示の状態。</summary>
    public virtual string StatusText => $"拡大率 {Zoom * 100:F0}%";

    public SplitDirection Direction
    {
        get => _direction;
        set
        {
            _direction = value;
            OnPanesChanged();
        }
    }

    /// <summary>1つ目の表示領域が占める割合。</summary>
    public double SplitRatio
    {
        get => _splitRatio;
        set
        {
            _splitRatio = Math.Clamp(value, 0.1, 0.9);
            OnPanesChanged();
        }
    }

    public double Zoom
    {
        get => _zoom;
        set
        {
            if (_zoom == value) return;
            var getPosition = SavePosition();
            _zoom = value;
            UpdateLayoutAndScroll(getPosition);
        }
    }

    public PaneLayout Panes => PaneLayout.Create(ActualWidth, ActualHeight, _direction, _splitRatio, VisualTreeHelper.GetDpi(this).PixelsPerDip, HasHorizontalBar);

    /// <summary>スクロールする部分の大きさ。左右で違うときは、小さいほう。</summary>
    public Size Viewport
    {
        get
        {
            if (!HasLayout) return default;
            var (left, right) = (GetBody(Panes.LeftPane), GetBody(Panes.RightPane));
            return new Size(Math.Min(left.Width, right.Width), Math.Min(left.Height, right.Height));
        }
    }

    public IReadOnlyList<BarMark> GetVerticalMarks(Side side) => _verticalMarks[(int)side];

    /// <summary>内容が替わったときに呼ぶ。先頭から表示する。</summary>
    protected virtual void Reset()
    {
        ScrollX = ScrollY = 0;
        CurrentIndex = -1;
        UpdateLayoutAndScroll(() => (0, 0));
    }

    /// <summary>色の設定が変わったときに描き直す。</summary>
    public void Refresh() => OnViewChanged();

    private void OnPanesChanged()
    {
        if (NeedsLayout) UpdateLayoutAndScroll(SavePosition());
        else ScrollTo(ScrollX, ScrollY);
    }

    private void UpdateLayoutAndScroll(Func<(double X, double Y)> getPosition)
    {
        PixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        CreateLayout();
        foreach (var side in new[] { Side.Left, Side.Right }) _verticalMarks[(int)side] = HasLayout && Section is not null ? CreateVerticalMarks(side) : [];
        var (x, y) = getPosition();
        ScrollTo(x, y);
    }

    // ---- スクロール ----

    public double GetScrollY(Side side) => side == Side.Left ? ScrollY : ScrollY + Shift;

    public void ScrollTo(double x, double y)
    {
        if (HasLayout)
        {
            var (content, viewport) = (ContentSize, Viewport);
            var height = Math.Max(0, content.Height - viewport.Height);
            ScrollX = Snap(Math.Clamp(x, 0, Math.Max(0, content.Width - viewport.Width)));
            ScrollY = Snap(Math.Clamp(y, Math.Min(0, -Shift), Math.Max(height, height - Shift))); // 左右がずれているときは、両方の端まで見せる
        }

        OnViewChanged();
    }

    /// <summary>片側のスクロールバーを動かしたとき。反対側も、同じだけ動く。</summary>
    public void ScrollTo(Side side, double y) => ScrollTo(ScrollX, side == Side.Left ? y : y - Shift);

    protected double Snap(double value) => Math.Round(value * PixelsPerDip) / PixelsPerDip;

    protected virtual void OnViewChanged()
    {
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new CompareViewAutomationPeer(this);

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateLayoutAndScroll(SavePosition());
    }

    protected override void OnRender(DrawingContext context)
    {
        context.DrawRectangle(WpfDrawSurface.GetBrush(HasLayout ? Theme.Canvas : Theme.Background), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (!HasLayout || Section is null) return;

        var panes = Panes;
        foreach (var area in new[] { panes.LeftArea, panes.RightArea }) context.DrawRectangle(WpfDrawSurface.GetBrush(Theme.BarTrack), null, new Rect(area.X, area.Y, area.Width, area.Height)); // スクロールバーの角の空き
        Draw(context, panes);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (!HasLayout) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            ZoomRequested?.Invoke(Math.Sign(e.Delta));
            return;
        }

        var amount = -e.Delta / 120.0 * WheelLines * LineStep;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) ScrollTo(ScrollX + amount * 2, ScrollY);
        else ScrollTo(ScrollX, ScrollY + amount);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Handled || !HasLayout || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;
        var control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);

        // 横にスクロールしない内容では、HomeとEndだけで先頭と末尾へ移動する
        var isVertical = control || !HasHorizontalBar;
        var page = Math.Max(LineStep, Viewport.Height - LineStep);
        (double X, double Y)? target = e.Key switch
        {
            Key.Down => (ScrollX, ScrollY + LineStep),
            Key.Up => (ScrollX, ScrollY - LineStep),
            Key.Right => (ScrollX + LineStep * 2, ScrollY),
            Key.Left => (ScrollX - LineStep * 2, ScrollY),
            Key.PageDown when !control => (ScrollX, ScrollY + page),
            Key.PageUp when !control => (ScrollX, ScrollY - page),
            Key.Home => isVertical ? (0, double.MinValue) : (0, ScrollY),
            Key.End => isVertical ? (ScrollX, double.MaxValue) : (ContentSize.Width, ScrollY),
            _ => null,
        };
        if (target is not { } to) return;
        ScrollTo(to.X, to.Y);
        e.Handled = true;
    }
}
