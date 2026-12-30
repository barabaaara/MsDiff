using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using MsDiff.App.Controls;
using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.App.Styles;
using MsDiff.Core;
using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Views;

/// <summary>メイン画面のうち、比較の実行と結果の表示を受け持つ。</summary>
public sealed partial class MainWindow
{
    /// <summary>この時間を超えたら、進み具合と中止ボタンを出す。</summary>
    private static readonly TimeSpan ProgressDelay = TimeSpan.FromMilliseconds(300);

    private readonly List<SheetPair> _sheetPairs = [];
    private FileComparison? _result;
    private (string Left, string Right) _comparedPaths;
    private CancellationTokenSource? _running;
    private (IComparedSection? Section, int Index, bool IsHidden) _summarized;

    private SheetComparison? SelectedSheet => (_tabs.SelectedItem as ListBoxItem)?.Tag as SheetComparison;

    private void CompareIfReady()
    {
        if (_leftPath.Text.Length > 0 && _rightPath.Text.Length > 0) _ = CompareAsync();
    }

    private async Task CompareAsync()
    {
        // エクスプローラーの「パスのコピー」で付く引用符を除く
        var paths = (Left: _leftPath.Text.Trim().Trim('"'), Right: _rightPath.Text.Trim().Trim('"'));
        if (paths.Left.Length == 0 || paths.Right.Length == 0)
        {
            ShowMessage("左右の両方のファイルを指定してください。");
            return;
        }

        if (paths != _comparedPaths) _sheetPairs.Clear(); // 別のファイルになったら、シートの組み合わせの指定は使えない
        _running?.Cancel();
        _preparing?.Cancel();
        _preparing = null;
        using var running = new CancellationTokenSource();
        _running = running;
        var step = CompareStep.Reading;
        var progress = new Progress<CompareStep>(s => step = s);
        var watch = Stopwatch.StartNew();
        _state.Text = "";

        try
        {
            var stamps = GetStamps(paths);
            var work = FileComparer.CompareAsync(paths.Left, paths.Right, _settings.CompareOptions, [.. _sheetPairs], progress, running.Token);
            while (await Task.WhenAny(work, Task.Delay(ProgressDelay)) != work)
            {
                if (_running != running) continue; // 次の比較が始まっているので、表示は任せる
                _cancelButton.Visibility = Visibility.Visible;
                _state.Text = $"{(step == CompareStep.Reading ? "読み込んでいます" : "比べています")}… {watch.Elapsed.TotalSeconds:F0}秒";
            }

            var result = await work;
            if (_running != running) return;
            var compared = watch.Elapsed;
            _comparedStamps = stamps;
            ShowResult(result, paths);

            // 描き終わるまで待ってから、表示までの時間を出す
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            if (_running != running || _result != result) return;
            _state.Text = $"{watch.Elapsed.TotalSeconds:F1}秒";
            Log.Time("比較", compared, $"{DescribeSize(result)} 差分 {result.DifferenceCount}");
            Log.Time("比較から表示まで", watch.Elapsed, $"メモリ {Environment.WorkingSet >> 20} MB");
        }
        catch (OperationCanceledException)
        {
            if (_running == running) ShowMessage("比較を中止しました。");
        }
        catch (Exception ex)
        {
            Log.Error(ex is CompareException { Error: var error } ? $"比較（{error}）" : "比較", ex); // 理由の種類だけを書く。ファイル名は書かない
            if (_running == running) ShowMessage(ErrorMessages.Get(ex));
            if (ex is OutOfMemoryException) GC.Collect();
        }
        finally
        {
            if (_running == running)
            {
                _running = null;
                _cancelButton.Visibility = Visibility.Collapsed;
            }
        }

        if (_running is null && _result is DocumentComparison && _wantedView == DocumentViewKind.Full) _ = ShowFullViewAsync();
    }

    /// <summary>記録に残す、比べた内容の量。</summary>
    private static string DescribeSize(FileComparison result) => result switch
    {
        WorkbookComparison book => $"シート {book.Sheets.Count}{(book.ComparesFormats ? " 書式あり" : "")}",
        DocumentComparison document => $"{(document.Slides.Count > 0 ? $"スライド {document.Slides.Count} " : "")}項目 {document.Rows.Length}",
        _ => "",
    };

    /// <summary>予想していないエラーを知らせ、比較前の状態に戻す。</summary>
    public void ShowError(Exception exception)
    {
        _running?.Cancel();
        ShowMessage(ErrorMessages.Get(exception));
    }

    /// <summary>結果の代わりに、案内やエラーの文を出す。</summary>
    private void ShowMessage(string text)
    {
        _result = null;
        _comparedPaths = default;
        _tabs.Items.Clear();
        _tabs.Visibility = Visibility.Collapsed;
        ShowSlides([]);
        _noteBar.Visibility = Visibility.Collapsed;
        CloseFullView();
        _area.Clear();
        UpdateViewButtons();

        // 1行目を見出し、残りを補足として見せる
        var lines = text.Split('\n', 2);
        _message.Inlines.Clear();
        _message.Inlines.Add(new Run(lines[0]) { FontSize = FluentStyles.Subtitle, FontWeight = FontWeights.SemiBold, Foreground = Foreground });
        if (lines.Length > 1) _message.Inlines.AddRange(new Inline[] { new LineBreak(), new Run(lines[1]) });
        _messagePanel.Visibility = Visibility.Visible;
        _state.Text = "";
        Title = "MsDiff";
        UpdateDetailRow();
        OnViewChanged();
    }

    private void ShowResult(FileComparison result, (string Left, string Right) paths)
    {
        // 同じファイルを比べ直したときは、見ていたシートと位置を保つ
        var isSameFiles = paths == _comparedPaths;
        var previous = isSameFiles ? SelectedSheet : null;
        var (scrollX, scrollY, row, showedPages) = (_area.View.ScrollX, _area.View.ScrollY, _area.View.ActiveRow, _area.ShowsPages);
        CloseFullView();
        if (!isSameFiles) _wantedView = GetDefaultView(result, paths.Left);

        _result = result;
        _comparedPaths = paths;
        _message.Text = "";
        _messagePanel.Visibility = Visibility.Collapsed;
        var (left, right) = (Path.GetFileName(paths.Left), Path.GetFileName(paths.Right));
        Title = left == right ? $"{left} - MsDiff" : $"{left} ⇔ {right} - MsDiff";
        ShowNotes(result);
        _tabs.Items.Clear();
        _tabs.Visibility = result is WorkbookComparison ? Visibility.Visible : Visibility.Collapsed;
        ShowSlides((result as DocumentComparison)?.Slides ?? []);
        UpdateDetailRow();
        UpdateViewButtons();

        switch (result)
        {
            case WorkbookComparison { Sheets.Count: 0 }:
                ShowMessage("比較できるシートがありません。");
                break;
            case WorkbookComparison book:
                if (ShowSheets(book, previous)) _area.View.ScrollTo(scrollX, scrollY);
                break;
            case DocumentComparison { Rows.Length: 0 }:
                ShowMessage("比較できる文字がありません。画像などの中身は比べられません。");
                break;
            case DocumentComparison document:
                _area.Show(document, _settings.CompareOptions);
                if (isSameFiles && showedPages) _area.View.ShowRow(row);
                else if (isSameFiles) _area.View.ScrollTo(scrollX, scrollY);
                FocusView();
                break;
        }
    }

    /// <summary>シートの見出しを並べ、最初に見せるシートを選ぶ。前に見ていたシートを選んだときはtrueを返す。</summary>
    private bool ShowSheets(WorkbookComparison book, SheetComparison? previous)
    {
        foreach (var sheet in book.Sheets) _tabs.Items.Add(CreateTab(sheet));
        var sheets = book.Sheets.ToList();
        var index = previous is null ? -1 : sheets.FindIndex(s => IsSame(s.Right, previous.Right) || (previous.Right is null && IsSame(s.Left, previous.Left)));
        _tabs.SelectedIndex = index >= 0 ? index : Math.Max(0, sheets.FindIndex(s => s.Kind != ChangeKind.Same)); // 差分のある最初のシート
        return index >= 0;

        static bool IsSame(Sheet? a, Sheet? b) => a is not null && b is not null && a.Name == b.Name;
    }

    private void ShowNotes(FileComparison result)
    {
        var notes = NoteMessages.Create(result);
        _noteBar.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _noteTitle.Text = "比べていない内容があります。";
        _noteBody.Text = string.Join("\n", notes.Select(n => "・" + n));
        _noteBody.Visibility = Visibility.Collapsed;
    }

    // ---- シートの見出し ----

    private ListBoxItem CreateTab(SheetComparison sheet)
    {
        var mark = sheet.Kind switch
        {
            ChangeKind.Added => "＋ ",
            ChangeKind.Deleted => "－ ",
            _ => "",
        };
        var isHidden = (sheet.Right ?? sheet.Left)!.Hidden;
        var tab = new ListBoxItem
        {
            Content = DifferenceMark.CreateLabel($"{mark}{sheet.Name}{(isHidden ? "（非表示）" : "")}", sheet.Kind != ChangeKind.Same),
            Tag = sheet,
            ContextMenu = new ContextMenu(),
            ToolTip = sheet.Kind switch
            {
                ChangeKind.Added => "右のファイルだけにあるシート（右クリックで、比べる相手を選べます）",
                ChangeKind.Deleted => "左のファイルだけにあるシート（右クリックで、比べる相手を選べます）",
                ChangeKind.Modified => $"差分 {sheet.Differences.Length}件",
                _ => "差分なし",
            },
        };

        AutomationProperties.SetName(tab, sheet.Name);

        // シートが多いと項目が増えるので、開くときに作る
        tab.ContextMenuOpening += (_, _) => FillTabMenu(tab.ContextMenu, sheet);
        return tab;
    }

    /// <summary>名前の違うシートを、組にして比べるためのメニュー。</summary>
    private void FillTabMenu(ContextMenu menu, SheetComparison sheet)
    {
        menu.Items.Clear();
        if (_result is not WorkbookComparison book) return;
        if (sheet.Right is { } right) menu.Items.Add(CreateChoices("左のシートを選ぶ", book.Left.Sheets, sheet.Left, name => new SheetPair(name, right.Name)));
        if (sheet.Left is { } left) menu.Items.Add(CreateChoices("右のシートを選ぶ", book.Right.Sheets, sheet.Right, name => new SheetPair(left.Name, name)));
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = "すべて元の組み合わせに戻す", IsEnabled = _sheetPairs.Count > 0 };
        reset.Click += (_, _) =>
        {
            _sheetPairs.Clear();
            _ = CompareAsync();
        };
        menu.Items.Add(reset);
    }

    private MenuItem CreateChoices(string header, IReadOnlyList<Sheet> sheets, Sheet? current, Func<string, SheetPair> createPair)
    {
        var parent = new MenuItem { Header = header };
        foreach (var sheet in sheets)
        {
            // 「_」はメニューのキー操作の印とみなされるので、文字としてそのまま出るようにする
            var item = new MenuItem { Header = new TextBlock { Text = sheet.Name }, IsChecked = sheet == current };
            AutomationProperties.SetName(item, sheet.Name);
            item.Click += (_, _) => PairSheets(createPair(sheet.Name));
            parent.Items.Add(item);
        }

        return parent;
    }

    private void PairSheets(SheetPair pair)
    {
        _sheetPairs.RemoveAll(p => p.Left == pair.Left || p.Right == pair.Right);
        _sheetPairs.Add(pair);
        _ = CompareAsync();
    }

    // ---- スライドの一覧 ----

    private IReadOnlyList<SlideComparison> _shownSlides = [];

    /// <summary>スライドの一覧を出す。PowerPoint以外では空を渡して隠す。</summary>
    private void ShowSlides(IReadOnlyList<SlideComparison> slides)
    {
        _shownSlides = slides;
        _slides.Show(slides);
        _slides.Visibility = _slideSplitter.Visibility = slides.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void GoToSlide(int index)
    {
        _area.View.GoToRows(_shownSlides[index].FirstRow, _shownSlides[index].RowCount);
        FocusView();
    }

    /// <summary>見ている場所のスライドを、一覧で選んだ状態にする。</summary>
    private void UpdateSlide()
    {
        if (_shownSlides.Count == 0 || !_area.View.HasLayout) return;
        var row = _area.View.ActiveRow;
        int low = 0, high = _shownSlides.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_shownSlides[middle].FirstRow <= row) low = middle;
            else high = middle - 1;
        }

        _slides.Select(low);
    }

    // ---- 表示中の内容 ----

    private void ShowSelectedSheet()
    {
        if (_result is not WorkbookComparison book || SelectedSheet is not { } sheet) return;
        ((ListBoxItem)_tabs.SelectedItem).BringIntoView();
        _area.Show(book, sheet, _settings.CompareOptions);
        FocusView();
    }

    /// <summary>見出しやボタンを押した後も、キー操作の相手を比較の内容にする。</summary>
    private void FocusView() => Dispatcher.BeginInvoke(() => _area.View.Focus());

    private void MoveDifference(int step)
    {
        if (_area.View.Section is not { Differences.Length: > 0 and var count }) return;
        var index = _area.View.CurrentIndex;
        _area.View.GoTo(index < 0 ? (step > 0 ? 0 : count - 1) : Math.Clamp(index + step, 0, count - 1));
    }

    private void MoveSheetOrSlide(int step)
    {
        if (_shownSlides.Count > 0) GoToSlide(Math.Clamp(_slides.SelectedIndex + step, 0, _shownSlides.Count - 1));
        else if (_tabs.Items.Count > 0) _tabs.SelectedIndex = Math.Clamp(_tabs.SelectedIndex + step, 0, _tabs.Items.Count - 1);
    }

    private void OnViewChanged()
    {
        UpdateSummary();
        UpdateDetail();
        UpdateSlide();
    }

    // ---- 詳細欄 ----

    private CellRange? _detailed;
    private IComparedSection? _detailedSection;

    private void UpdateDetailRow()
    {
        var isVisible = _settings.ShowsDetail && _result is not null;
        _detail.Visibility = _detailSplitter.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        _detailRow.Height = new GridLength(isVisible ? _settings.DetailHeight : 0);
    }

    /// <summary>選んだセルや段落の全文を出す。範囲を選んでいるときは、左上のものを出す。</summary>
    private void UpdateDetail()
    {
        if (!_settings.ShowsDetail)
        {
            _detailedSection = null;
            return;
        }

        var (section, selection) = (_area.View.Section, _area.View.Selection);
        if (_detailedSection == section && _detailed == selection && section is not null) return; // スクロールしただけなら変わらない
        (_detailedSection, _detailed) = (section, selection);
        if (selection is not { } range)
        {
            _detail.Clear();
            return;
        }

        var options = _settings.CompareOptions;
        switch (_result, section)
        {
            case (WorkbookComparison book, SheetComparison sheet):
                var (leftCell, rightCell) = range.Shape >= 0 ? CellDetail.Create(sheet, range.Shape, options) : CellDetail.Create(book, sheet, range.Top, range.Left, options);
                _detail.Show(leftCell, rightCell);
                break;
            case (_, DocumentComparison document):
                var (left, right) = CellDetail.Create(document, range.Top, range.Side, range.Left, options);
                _detail.Show(left, right);
                break;
            default:
                _detail.Clear();
                break;
        }
    }

    // ---- ステータスバー ----

    private void UpdateSummary()
    {
        var view = _area.View;
        var state = (view.Section, view.CurrentIndex, _area.IsCurrentHidden);
        if (_result is not null && _summarized == state) return; // スクロールしただけなら変わらない
        _summarized = state;
        var count = view.Section?.Differences.Length ?? 0;
        _previousButton.IsEnabled = count > 0 && view.CurrentIndex != 0;
        _nextButton.IsEnabled = count > 0 && view.CurrentIndex != count - 1;
        _summary.Text = _result is { } result && view.Section is { } section ? CreateSummary(result, section, view.CurrentIndex) : "";
        if (_area.IsCurrentHidden) _summary.Text += "　　この差分は実物表示に出ていません（内容は詳細欄で確認できます）";
    }

    private static string CreateSummary(FileComparison result, IComparedSection section, int index)
    {
        if (result.DifferenceCount == 0) return "差分なし";
        var count = section.Differences.Length;
        if (count == 0) return $"このシートは差分なし（ファイル全体で {result.DifferenceCount}件）";

        int Count(ChangeKind kind) => section.Differences.Count(d => d.Kind == kind);
        var text = $"{(index < 0 ? $"差分 {count}件" : $"差分 {index + 1} / {count}")}　　変更 {Count(ChangeKind.Modified)}・追加 {Count(ChangeKind.Added)}・削除 {Count(ChangeKind.Deleted)}";
        if (result is WorkbookComparison) text += $"　　ファイル全体で {result.DifferenceCount}件";
        if (section.IsApproximate) text += "　　違いが多いため、対応付けが大まかになっています";
        return text;
    }
}
