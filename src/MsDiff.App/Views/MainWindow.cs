using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using MsDiff.App.Controls;
using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.App.Styles;
using MsDiff.Core.Model;

namespace MsDiff.App.Views;

/// <summary>メイン画面。このファイルは、画面の組み立てと操作の受け付けを受け持つ。</summary>
public sealed partial class MainWindow : Window
{
    private static readonly double[] ZoomSteps = [0.5, 0.6, 0.7, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3];

    private readonly TextBox _leftPath = CreatePathBox("LeftPath", "左のファイル");
    private readonly TextBox _rightPath = CreatePathBox("RightPath", "右のファイル");
    private readonly CompareArea _area = new();
    private readonly TextBlock _message = new() { Name = "Message", TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, LineHeight = 24 };
    private readonly StackPanel _messagePanel = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40), IsHitTestVisible = false };
    private readonly ListBox _tabs = new() { Name = "Sheets", Style = FluentStyles.TabList, Focusable = false, Visibility = Visibility.Collapsed };
    private readonly SlideList _slides = new();
    private readonly Splitter _slideSplitter = new() { Name = "SlideListSplitter", Width = 8, Cursor = Cursors.SizeWE, ToolTip = "動かすとスライドの一覧の幅が変わります。" };
    private readonly DetailPane _detail = new();
    private readonly Splitter _detailSplitter = new() { Name = "DetailSplitter", Height = 8, Cursor = Cursors.SizeNS, ToolTip = "動かすと詳細欄の高さが変わります。" };
    private readonly RowDefinition _detailRow = new();
    private readonly TextBlock _noteTitle = CreateNoteText("NoteTitle");
    private readonly TextBlock _noteBody = CreateNoteText("NoteBody");
    private readonly MessageBar _noteBar;
    private readonly TextBlock _modeNote = CreateNoteText("ModeNote");
    private readonly MessageBar _modeBar;
    private readonly TextBlock _summary = new() { Name = "Summary", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _state = new() { Name = "State", VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _cancelButton = new() { Name = "CancelCompare", Content = "中止 (Esc)", MinHeight = 24, Visibility = Visibility.Collapsed };
    private readonly Button _previousButton = CreateToolButton("PreviousDifference", IconShapes.Previous, "前の差分", "前の差分へ移動 (Alt + ↑)");
    private readonly Button _nextButton = CreateToolButton("NextDifference", IconShapes.Next, "次の差分", "次の差分へ移動 (Alt + ↓)");
    private readonly ToggleButton _sideBySide = CreateToggleButton("SideBySide", IconShapes.SideBySide, "左右", "左右に並べる");
    private readonly ToggleButton _stacked = CreateToggleButton("Stacked", IconShapes.Stacked, "上下", "上下に並べる");
    private readonly ToggleButton _showDetail = CreateToggleButton("ShowDetail", IconShapes.Detail, "詳細欄", "選んだセルの全文を画面の下に出す");
    private readonly ToggleButton _simpleView = CreateToggleButton("SimpleView", IconShapes.SimpleView, "簡易", "文字を上から順に並べる");
    private readonly ToggleButton _fullView = CreateToggleButton("FullView", IconShapes.FullView, "実物", "WordやPowerPointで開いたときの見た目で並べる");
    private readonly ToggleButton _formulas = CreateToggleButton("CompareFormulas", IconShapes.Formula, "数式", "数式を比べる。行や列の増減で番地がずれただけの数式は、同じとみなす");
    private readonly ToggleButton _formats = CreateToggleButton("CompareFormats", IconShapes.Format, "書式", "文字の色、塗りつぶし、罫線などを表示して比べる");
    private readonly ToggleButton _shapes = CreateToggleButton("CompareShapes", IconShapes.Shape, "図形", "図形の中の文字を表示して比べる");
    private readonly Border _sheetSeparator = CreateSeparator();
    private readonly Border _viewSeparator = CreateSeparator();
    private readonly ComboBox _zoom = new() { Name = "Zoom", ToolTip = "拡大率 (Ctrl + ホイール、Ctrl + 0 で100%)\n実物表示の100%は、ページの幅に合わせた大きさ", Width = 88, Margin = new Thickness(0, 0, 4, 0) };

    private AppSettings _settings;

    public MainWindow(AppSettings settings, string? leftPath, string? rightPath)
    {
        StartupLog.Mark("部品の作成");
        _settings = settings;
        Title = "MsDiff";
        MinWidth = 680;
        MinHeight = 400;
        FontFamily = FluentStyles.FontFamily;
        FontSize = FluentStyles.Body;
        Background = WpfDrawSurface.GetBrush(Theme.Canvas);
        Foreground = WpfDrawSurface.GetBrush(FluentColors.NeutralForeground1);
        WindowCaption.SetColor(this, Theme.Canvas);
        AllowDrop = true;
        UseLayoutRounding = true; // 部品の位置を画面のピクセルに合わせる。表は文字を直接描くので、位置に端数があるとぼやける
        RestorePlacement(settings.Window);
        _noteBar = CreateNoteBar();
        _modeBar = new MessageBar(_modeNote) { Margin = new Thickness(8, 8, 8, 0), Visibility = Visibility.Collapsed };
        Content = CreateContent();
        ApplySettings();

        _tabs.SelectionChanged += (_, _) => ShowSelectedSheet();
        _slides.SlidePressed += GoToSlide;
        _area.ViewChanged += (_, _) => OnViewChanged();
        _area.ZoomRequested += StepZoom;
        _cancelButton.Click += (_, _) => (_running ?? _preparing)?.Cancel();
        ShowMessage("比べたい2つのファイルを指定してください。\nここにドラッグ＆ドロップすることもできます。");

        _leftPath.Text = leftPath ?? "";
        _rightPath.Text = rightPath ?? "";
        Loaded += (_, _) =>
        {
            StartupLog.Mark("画面の配置");
            CompareIfReady();
        };
        ContentRendered += (_, _) => OnStarted();
        Closing += (_, _) => SettingsStore.Default.Save(_settings with { Window = GetPlacement() });
        Closed += (_, _) =>
        {
            _running?.Cancel();
            CloseFullView();
        };
    }

    /// <summary>画面が表示された後の処理。起動を速くするため、急がない準備はここに回す。</summary>
    private void OnStarted()
    {
        StartupLog.Mark("画面の描画");
        StartupLog.Write();
        Dispatcher.BeginInvoke(_detail.Prepare, DispatcherPriority.ApplicationIdle);
        _ = SwitchToGpuAsync();
        _ = Task.Run(WorkFolder.DeleteOld);
    }

    /// <summary>
    /// 描画をGPUに切り替える。準備は描画用のスレッドで進むので操作は止まらないが、
    /// 終わるまでの0.6秒ほどは新しい内容が画面に出ない。そのため、起動と同時に始まった比較があれば、その結果を先に見せる。
    /// </summary>
    private async Task SwitchToGpuAsync()
    {
        // 比較が終わった直後は、結果がまだ画面に出ていないことがある。続けて2回、比較中でないことを確かめてから切り替える
        for (var idleCount = 0; idleCount < 2;)
        {
            await Task.Delay(100);
            idleCount = _running is null ? idleCount + 1 : 0;
        }

        RenderOptions.ProcessRenderMode = RenderMode.Default;
        InvalidateVisual(); // 次に描くときに切り替わる
    }

    // ---- 画面の組み立て ----

    private static TextBox CreatePathBox(string name, string label)
    {
        var box = new TextBox { Name = name, Tag = label };
        AutomationProperties.SetName(box, label);
        return box;
    }

    private static TextBlock CreateNoteText(string name) => new() { Name = name, TextWrapping = TextWrapping.Wrap, LineHeight = 20, Margin = new Thickness(0, 6, 8, 6), VerticalAlignment = VerticalAlignment.Center };

    private static Button CreateToolButton(string name, IconShape icon, string text, string toolTip) => CreateButton<Button>(name, icon, text, toolTip, FluentStyles.SubtleButton).Button;

    private static ToggleButton CreateToggleButton(string name, IconShape shape, string text, string toolTip)
    {
        var (button, icon) = CreateButton<ToggleButton>(name, shape, text, toolTip, FluentStyles.SubtleToggleButton);
        button.Checked += (_, _) => icon.IsFilled = true;
        button.Unchecked += (_, _) => icon.IsFilled = false;
        return button;
    }

    /// <summary>アイコンと文字を並べたボタンを作る。</summary>
    /// <param name="name">画面の自動テストが、ボタンを見つけるための名前。</param>
    /// <param name="text">文字。空なら、アイコンだけのボタンにする。</param>
    private static (T Button, Icon Icon) CreateButton<T>(string name, IconShape shape, string text, string toolTip, Style? style) where T : ButtonBase, new()
    {
        var icon = new Icon { Shape = shape };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon } };
        if (text.Length > 0) content.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center });
        var button = new T
        {
            Name = name,
            Content = content,
            ToolTip = toolTip,
            Padding = new Thickness(5, 0, 5, 0),
            Margin = new Thickness(0, 0, 4, 0),
            Focusable = false, // 押した後も、キー操作の相手を比較の内容のままにする
        };
        if (style is not null) button.Style = style;
        AutomationProperties.SetName(button, text.Length > 0 ? text : toolTip);
        return (button, icon);
    }

    private static Border CreateSeparator() => new() { Width = 1, Height = 20, Margin = new Thickness(4, 0, 8, 0), Background = WpfDrawSurface.GetBrush(FluentColors.NeutralStroke2) };

    private UIElement CreateContent()
    {
        var grid = new Grid();
        AddRow(CreateToolBar(), GridLength.Auto);
        AddRow(CreateFileRow(), GridLength.Auto);
        AddRow(_modeBar, GridLength.Auto); // 注意が必要になることがあるので、上に置く
        AddRow(_noteBar, GridLength.Auto);

        var center = new Grid { Margin = new Thickness(8, 8, 8, 0) };
        center.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        center.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        center.ColumnDefinitions.Add(new ColumnDefinition());
        _slideSplitter.DragDelta += (_, e) =>
        {
            _settings = (_settings with { SlideListWidth = _settings.SlideListWidth + e.HorizontalChange }).Normalize();
            _slides.Width = _settings.SlideListWidth;
        };
        Grid.SetColumn(_slideSplitter, 1);
        Grid.SetColumn(_area, 2);
        Grid.SetColumn(_messagePanel, 2);
        _messagePanel.Children.Add(new Icon { Shape = IconShapes.Files, Width = 48, Height = 48, Margin = new Thickness(0, 0, 0, 12) });
        _messagePanel.Children.Add(_message);
        TextElement.SetForeground(_messagePanel, WpfDrawSurface.GetBrush(FluentColors.NeutralForeground3));
        center.Children.Add(_slides);
        center.Children.Add(_slideSplitter);
        center.Children.Add(_area);
        center.Children.Add(_messagePanel);
        AddRow(center, new GridLength(1, GridUnitType.Star));

        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        _tabs.ItemsPanel = new ItemsPanelTemplate(row);
        _tabs.Margin = new Thickness(8, 0, 8, 0);
        AddRow(_tabs, GridLength.Auto);

        _detailSplitter.DragDelta += (_, e) =>
        {
            _settings = (_settings with { DetailHeight = _settings.DetailHeight - e.VerticalChange }).Normalize();
            UpdateDetailRow();
        };
        AddRow(_detailSplitter, GridLength.Auto);
        _detail.Margin = new Thickness(8, 0, 8, 0);
        grid.RowDefinitions.Add(_detailRow);
        Grid.SetRow(_detail, grid.RowDefinitions.Count - 1);
        grid.Children.Add(_detail);
        AddRow(CreateStatusBar(), GridLength.Auto);
        return grid;

        void AddRow(UIElement element, GridLength height)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
            Grid.SetRow(element, grid.RowDefinitions.Count - 1);
            grid.Children.Add(element);
        }
    }

    private UIElement CreateToolBar()
    {
        var compare = CreateButton<Button>("Compare", IconShapes.Compare, "比較", "ファイルを読み直して比較する (F5)", FluentStyles.PrimaryButton).Button;
        var swap = CreateToolButton("Swap", IconShapes.Swap, "入れ替え", "左右のファイルを入れ替える");
        var options = CreateToolButton("Settings", IconShapes.Settings, "設定", "比べ方と差分の色を変える");
        compare.Click += (_, _) => _ = CompareAsync();
        swap.Click += (_, _) => Swap();
        options.Click += (_, _) => ShowSettings();
        _previousButton.Click += (_, _) => MoveDifference(-1);
        _nextButton.Click += (_, _) => MoveDifference(1);
        _sideBySide.Click += (_, _) => ChangeSplit(SplitDirection.SideBySide);
        _stacked.Click += (_, _) => ChangeSplit(SplitDirection.Stacked);
        _simpleView.Click += (_, _) => ChangeView(DocumentViewKind.Simple);
        _fullView.Click += (_, _) => ChangeView(DocumentViewKind.Full);
        foreach (var button in new[] { _formulas, _formats, _shapes }) button.Click += (_, _) => ChangeContents();
        _showDetail.Click += (_, _) =>
        {
            _settings = _settings with { ShowsDetail = _showDetail.IsChecked == true };
            UpdateDetailRow();
            UpdateDetail();
        };

        AutomationProperties.SetName(_zoom, "拡大率");
        foreach (var step in ZoomSteps) _zoom.Items.Add($"{step * 100:F0}%");
        _zoom.SelectionChanged += (_, _) =>
        {
            if (_zoom.SelectedIndex >= 0) ChangeZoom(ZoomSteps[_zoom.SelectedIndex]);
        };
        _zoom.DropDownClosed += (_, _) => _area.View.Focus();

        options.Margin = new Thickness(0);
        var space = new Border();
        var panel = new ToolPanel(space, [[options, _showDetail], [_sideBySide, _stacked], [_formulas, _formats, _shapes, _simpleView, _fullView], [swap], [_previousButton, _nextButton], [compare]]);
        foreach (var element in new UIElement[]
        {
            compare, swap, CreateSeparator(), _previousButton, _nextButton, CreateSeparator(), _sideBySide, _stacked, CreateSeparator(),
            _simpleView, _fullView, _viewSeparator, _formulas, _formats, _shapes, _sheetSeparator, _zoom, space, _showDetail, options,
        }) panel.Children.Add(element);
        return new Border
        {
            Background = WpfDrawSurface.GetBrush(FluentColors.NeutralBackground1),
            BorderBrush = WpfDrawSurface.GetBrush(FluentColors.NeutralStroke2),
            BorderThickness = new Thickness(1),
            CornerRadius = FluentStyles.LargeRadius,
            Padding = new Thickness(7),
            Margin = new Thickness(8, 8, 8, 0),
            Child = panel,
        };
    }

    private UIElement CreateFileRow()
    {
        var grid = new Grid { Margin = new Thickness(8, 8, 8, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Add(_leftPath, 0);
        Add(_rightPath, 2);
        return grid;

        void Add(TextBox box, int column)
        {
            var browse = CreateButton<Button>(box.Name + "Browse", IconShapes.Open, "参照", "ファイルを選ぶ", style: null).Button;
            browse.Margin = new Thickness(4, 0, 0, 0);
            browse.Click += (_, _) => Browse(box);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) _ = CompareAsync();
            };

            // 欄の上では、文字ではなくファイルのドロップとして受け取る
            box.PreviewDragOver += OnFileDragOver;
            box.PreviewDrop += (_, e) => OnFileDrop(e, box);

            var panel = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            panel.Children.Add(browse);
            panel.Children.Add(box);
            Grid.SetColumn(panel, column);
            grid.Children.Add(panel);
        }
    }

    /// <summary>比べていない内容があることを知らせる帯。</summary>
    private MessageBar CreateNoteBar()
    {
        var open = new Button { Name = "ShowNotes", Content = "内容を見る", ToolTip = "比べていない内容の一覧を出す", MinHeight = 24, Margin = new Thickness(0, 4, 4, 4), Focusable = false };
        var close = CreateToolButton("CloseNotes", IconShapes.Dismiss, "", "この知らせを閉じる");
        close.Margin = new Thickness(0);
        _noteBody.Margin = new Thickness(0, 0, 8, 6);
        var bar = new MessageBar(new StackPanel { Children = { _noteTitle, _noteBody } }, open, close) { Margin = new Thickness(8, 8, 8, 0), Visibility = Visibility.Collapsed };
        open.Click += (_, _) => _noteBody.Visibility = _noteBody.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        close.Click += (_, _) => bar.Visibility = Visibility.Collapsed;
        return bar;
    }

    private UIElement CreateStatusBar()
    {
        var panel = new DockPanel { Margin = new Thickness(12, 2, 8, 2), MinHeight = 28 };
        TextElement.SetFontSize(panel, FluentStyles.Caption);
        TextElement.SetForeground(panel, WpfDrawSurface.GetBrush(FluentColors.NeutralForeground3));
        DockPanel.SetDock(_cancelButton, Dock.Right);
        DockPanel.SetDock(_state, Dock.Right);
        _state.Margin = new Thickness(12, 0, 12, 0);
        panel.Children.Add(_cancelButton);
        panel.Children.Add(_state);
        panel.Children.Add(_summary);
        return panel;
    }

    // ---- 設定 ----

    /// <summary>設定の内容を、画面のすべての部品に反映する。</summary>
    private void ApplySettings()
    {
        DifferenceColors.TryParse(_settings.DifferenceColor, out var color);
        Theme.Difference = DifferenceColors.From(color);
        _detail.Reset();
        _detailedSection = null;
        _showDetail.IsChecked = _settings.ShowsDetail;
        (_formulas.IsChecked, _formats.IsChecked, _shapes.IsChecked) = (_settings.ComparesFormulas, _settings.ComparesFormats, _settings.ComparesShapes);
        _slides.Width = _settings.SlideListWidth;
        UpdateDetailRow();
        ChangeSplit(_settings.SplitDirection);
        ApplyZoom();
        _area.Refresh();
    }

    private void ShowSettings()
    {
        var dialog = new SettingsWindow(_settings) { Owner = this };
        if (dialog.ShowDialog() != true) return;

        var before = _settings;
        var needsCompare = _result is not null && dialog.Result.CompareOptions != (_result is WorkbookComparison ? _settings.CompareOptions
            : _settings.CompareOptions with // WordとPowerPointでは、Excelだけの設定が変わっても結果は同じ
            {
                ComparesFormulas = dialog.Result.ComparesFormulas,
                ComparesFormats = dialog.Result.ComparesFormats,
                ComparesShapes = dialog.Result.ComparesShapes,
            });
        _settings = dialog.Result;
        SettingsStore.Default.Save(_settings);
        ApplySettings();
        DifferenceMark.Refresh(_tabs);
        DifferenceMark.Refresh(_slides);
        UpdateDetail();
        ApplyViewSettings(before, needsCompare);
        if (needsCompare) _ = CompareAsync();
    }

    private void ChangeSplit(SplitDirection direction)
    {
        _settings = _settings with { SplitDirection = direction };
        _sideBySide.IsChecked = direction == SplitDirection.SideBySide;
        _stacked.IsChecked = direction == SplitDirection.Stacked;
        if (_area.View.Direction != direction) _area.SetSplit(direction, 0.5);
    }

    /// <summary>Excelで比べる内容（数式、書式、図形）をボタンで切り替え、比べ直す。</summary>
    private void ChangeContents()
    {
        _settings = _settings with { ComparesFormulas = _formulas.IsChecked == true, ComparesFormats = _formats.IsChecked == true, ComparesShapes = _shapes.IsChecked == true };
        _ = CompareAsync();
    }

    /// <summary>表示中のものの拡大率。実物表示では、簡易表示と別の値を使う。</summary>
    private double CurrentZoom => _area.ShowsPages ? _settings.PageZoom : _settings.Zoom;

    private void ChangeZoom(double zoom)
    {
        _settings = _area.ShowsPages ? _settings with { PageZoom = zoom } : _settings with { Zoom = zoom };
        ApplyZoom();
    }

    private void ApplyZoom()
    {
        _zoom.SelectedIndex = Array.FindIndex(ZoomSteps, s => Math.Abs(s - CurrentZoom) < 0.001);
        _area.SetZoom(_settings.Zoom, _settings.PageZoom);
    }

    private void StepZoom(int direction)
    {
        var next = direction > 0 ? ZoomSteps.FirstOrDefault(s => s > CurrentZoom + 0.001) : ZoomSteps.LastOrDefault(s => s < CurrentZoom - 0.001);
        if (next > 0) ChangeZoom(next);
    }

    private void RestorePlacement(WindowPlacement? placement)
    {
        Width = 1280;
        Height = 800;
        if (placement is not { Width: >= 200, Height: >= 200 }) return;

        // 画面の構成が変わって、見えない場所に出てしまうのを防ぐ
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var title = new Rect(placement.Left, placement.Top, placement.Width, 30);
        title.Intersect(screen);
        if (title.IsEmpty || title.Width < 100 || title.Height < 10) return;

        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (placement.Left, placement.Top, Math.Min(placement.Width, screen.Width), Math.Min(placement.Height, screen.Height));
        if (placement.IsMaximized) WindowState = WindowState.Maximized;
    }

    private WindowPlacement? GetPlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        return bounds.IsEmpty || !double.IsFinite(bounds.Left) ? _settings.Window
            : new WindowPlacement(bounds.Left, bounds.Top, bounds.Width, bounds.Height, WindowState == WindowState.Maximized);
    }

    // ---- ファイルの指定 ----

    private void Browse(TextBox box)
    {
        var dialog = new OpenFileDialog
        {
            Title = "比較するファイルを選ぶ",
            Filter = "Excel、Word、PowerPointのファイル|*.xlsx;*.xlsm;*.xls;*.docx;*.docm;*.pptx;*.pptm|すべてのファイル|*.*",
        };
        if (File.Exists(box.Text)) dialog.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(box.Text));
        if (dialog.ShowDialog(this) != true) return;
        box.Text = dialog.FileName;
        CompareIfReady();
    }

    private void Swap()
    {
        (_leftPath.Text, _rightPath.Text) = (_rightPath.Text, _leftPath.Text);
        CompareIfReady();
    }

    protected override void OnDragOver(DragEventArgs e) => OnFileDragOver(this, e);

    protected override void OnDrop(DragEventArgs e)
    {
        var point = e.GetPosition(this);
        var isLeft = _settings.SplitDirection == SplitDirection.SideBySide ? point.X < ActualWidth / 2 : point.Y < ActualHeight / 2;
        OnFileDrop(e, isLeft ? _leftPath : _rightPath);
    }

    private static void OnFileDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFileDrop(DragEventArgs e, TextBox target)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        if (files.Length >= 2) (_leftPath.Text, _rightPath.Text) = (files[0], files[1]);
        else target.Text = files[0];
        CompareIfReady();
    }

    // ---- キー操作 ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key; // Altと一緒に押したキーは、SystemKeyに入る
        var modifiers = Keyboard.Modifiers;
        switch (key)
        {
            case Key.F5:
                _ = CompareAsync();
                break;
            case Key.Escape when (_running ?? _preparing) is { } working:
                working.Cancel();
                break;
            case Key.Down when modifiers == ModifierKeys.Alt:
                MoveDifference(1);
                break;
            case Key.Up when modifiers == ModifierKeys.Alt:
                MoveDifference(-1);
                break;
            case Key.PageDown when modifiers == ModifierKeys.Control:
                MoveSheetOrSlide(1);
                break;
            case Key.PageUp when modifiers == ModifierKeys.Control:
                MoveSheetOrSlide(-1);
                break;
            case Key.D0 or Key.NumPad0 when modifiers == ModifierKeys.Control:
                ChangeZoom(1);
                break;
            case Key.OemPlus or Key.Add when modifiers.HasFlag(ModifierKeys.Control):
                StepZoom(1);
                break;
            case Key.OemMinus or Key.Subtract when modifiers.HasFlag(ModifierKeys.Control):
                StepZoom(-1);
                break;
            case Key.C when modifiers == ModifierKeys.Control && _area.View.IsKeyboardFocused:
                CopySelection();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void CopySelection()
    {
        if (_area.View.CreateSelectedText() is not { Length: > 0 } text) return; // 反対側にしかない場所など、写す文字がない
        try
        {
            Clipboard.SetDataObject(text, copy: true);
            _state.Text = "コピーしました";
        }
        catch (ExternalException ex) // ほかのソフトがクリップボードを使っている
        {
            Log.Error("コピー", ex);
            _state.Text = "コピーできませんでした。もう一度お試しください。";
        }
    }
}
