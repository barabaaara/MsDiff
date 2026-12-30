using System.Diagnostics;
using System.IO;
using System.Windows;
using MsDiff.App.FullView;
using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.Core;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.App.Views;

/// <summary>メイン画面のうち、WordとPowerPointの、簡易表示と実物表示の切り替えを受け持つ。</summary>
public sealed partial class MainWindow
{
    /// <summary>見せたい表示。実物表示の準備ができるまでは、簡易表示を見せる。</summary>
    private DocumentViewKind _wantedView;
    private FullViewContent? _full;
    private CancellationTokenSource? _preparing;

    /// <summary>比べたときの、ファイルの更新日時と大きさ。その後で変わっていないかを確かめるために使う。</summary>
    private ((DateTime Time, long Length) Left, (DateTime Time, long Length) Right) _comparedStamps;

    private static ((DateTime, long), (DateTime, long)) GetStamps((string Left, string Right) paths)
    {
        return (Get(paths.Left), Get(paths.Right));

        static (DateTime, long) Get(string path)
        {
            try
            {
                return new FileInfo(path) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length) : default;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return default; // 開けない理由は、比較のときに示す
            }
        }
    }

    /// <summary>設定で決めた、最初に見せる表示（R-03）。</summary>
    private DocumentViewKind GetDefaultView(FileComparison result, string path) =>
        result is not DocumentComparison ? DocumentViewKind.Simple : FileComparer.GetKind(path) == FileKind.Word ? _settings.WordView : _settings.PowerPointView;

    /// <summary>表示中のファイルの種類の、ソフトの名前。</summary>
    private string OfficeName => FileComparer.GetKind(_comparedPaths.Left) == FileKind.Word ? "Word" : "PowerPoint";

    /// <summary>ボタンで一時的に切り替える（R-04）。</summary>
    private void ChangeView(DocumentViewKind view)
    {
        _wantedView = view;
        if (view == DocumentViewKind.Full) _ = ShowFullViewAsync();
        else ShowSimpleView();
        FocusView();
    }

    private void ShowSimpleView()
    {
        _preparing?.Cancel();
        _preparing = null;
        _cancelButton.Visibility = _running is null ? Visibility.Collapsed : Visibility.Visible;
        _area.ShowSimple();
        _modeBar.Visibility = Visibility.Collapsed;
        _state.Text = "";
        ApplyZoom();
        UpdateViewButtons();
    }

    /// <summary>実物表示に切り替える。準備がまだなら、簡易表示を見せたまま準備する（R-08）。</summary>
    private async Task ShowFullViewAsync()
    {
        if (_result is not DocumentComparison document || _preparing is not null || _running is not null)
        {
            UpdateViewButtons();
            return;
        }

        if (_full is { } ready)
        {
            ShowPages(ready);
            return;
        }

        if (GetStamps(_comparedPaths) != _comparedStamps)
        {
            // 比べた後でファイルが変わっていると、違う場所に色が付いてしまう。比べ直してから準備する
            await CompareAsync();
            return;
        }

        using var preparing = new CancellationTokenSource();
        _preparing = preparing;
        _modeBar.Visibility = Visibility.Collapsed;
        UpdateViewButtons();
        var step = FullViewStep.Marking;
        var progress = new Progress<FullViewStep>(s => step = s);
        var watch = Stopwatch.StartNew();
        try
        {
            DifferenceColors.TryParse(_settings.DifferenceColor, out var color);
            var work = FullViewBuilder.CreateAsync(document, _comparedPaths, _settings.FullViewMode, color & 0xFFFFFF, progress, preparing.Token);
            while (await Task.WhenAny(work, Task.Delay(ProgressDelay)) != work)
            {
                if (_preparing != preparing) continue; // 別の処理が始まっているので、表示は任せる
                _cancelButton.Visibility = Visibility.Visible;
                _state.Text = $"実物表示を準備しています（{DescribeStep(step)}）… {watch.Elapsed.TotalSeconds:F0}秒";
            }

            var content = await work;
            if (_preparing != preparing)
            {
                await content.CloseAsync();
                return;
            }

            _full = content;
            ShowPages(content);
            _state.Text = $"実物表示の準備 {watch.Elapsed.TotalSeconds:F1}秒";
            var marks = Enumerable.Range(0, document.Differences.Length).Count(content.Pages.IsShown);
            Log.Time("実物表示の準備", watch.Elapsed, $"{(content.IsCompatible ? "互換" : "Office")} ページ {content.Pages.Left.Pages.Count}と{content.Pages.Right.Pages.Count} 差分 {document.Differences.Length} 表示に出た差分 {marks} メモリ {Environment.WorkingSet >> 20} MB");
        }
        catch (OperationCanceledException)
        {
            if (_preparing == preparing) ReturnToSimple("実物表示の準備を中止しました。");
        }
        catch (Exception ex)
        {
            Log.Error("実物表示", ex);
            if (_preparing != preparing) return;
            ReturnToSimple("");
            _modeNote.Text = ex is FullViewException known
                ? FullViewMessages.GetFailed(OfficeName, known.Error, known.OfficeError)
                : $"実物表示にできないため、簡易表示で続けます。{ErrorMessages.Get(ex)}"; // ファイルを読み直せないときなど
            _modeBar.SetWarning(true);
            _modeBar.Visibility = Visibility.Visible;
        }
        finally
        {
            if (_preparing == preparing)
            {
                _preparing = null;
                _cancelButton.Visibility = Visibility.Collapsed;
                UpdateViewButtons();
            }
        }

        void ReturnToSimple(string message)
        {
            _wantedView = DocumentViewKind.Simple;
            _state.Text = message;
        }
    }

    private string DescribeStep(FullViewStep step) => step switch
    {
        FullViewStep.Marking => "差分に色を付けています",
        FullViewStep.ConvertingWithOffice => $"{OfficeName}で変換しています",
        FullViewStep.ConvertingWithBrowser => "互換モードで変換しています",
        _ => "差分の位置を調べています",
    };

    private void ShowPages(FullViewContent content)
    {
        _area.ShowPages(content);
        ApplyZoom();
        _modeNote.Text = content.IsCompatible ? FullViewMessages.GetCompatible(OfficeName, content.OfficeError) : "";
        _modeBar.SetWarning(false);
        _modeBar.Visibility = content.IsCompatible ? Visibility.Visible : Visibility.Collapsed;
        UpdateViewButtons();
    }

    /// <summary>実物表示を閉じ、準備の途中なら中止する。一時ファイルもすぐに消す。</summary>
    private void CloseFullView()
    {
        _preparing?.Cancel();
        _preparing = null;
        _area.ClosePages();
        _modeBar.Visibility = Visibility.Collapsed;
        if (_full is { } content) _ = content.CloseAsync();
        _full = null;
        ApplyZoom();
    }

    private void UpdateViewButtons()
    {
        Show(_result is DocumentComparison { Rows.Length: > 0 }, _simpleView, _fullView, _viewSeparator);
        _fullView.IsChecked = _area.ShowsPages || _preparing is not null;
        _simpleView.IsChecked = _fullView.IsChecked != true;
        Show(_result is WorkbookComparison, _formulas, _formats, _shapes, _sheetSeparator);
        foreach (var button in new[] { _formulas, _formats, _shapes }) button.IsEnabled = _result is WorkbookComparison { Left.HasDetails: true, Right.HasDetails: true }; // 旧形式（.xls）では、値しか比べられない

        static void Show(bool isVisible, params UIElement[] elements)
        {
            foreach (var element in elements) element.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>設定画面で変えた内容を、表示中のものに反映する。</summary>
    /// <param name="comparesAgain">この後で比べ直すか。そのときは、表示の準備も比べた後に行う。</param>
    private void ApplyViewSettings(AppSettings before, bool comparesAgain)
    {
        if (_result is not DocumentComparison document) return;
        if (before.WordView != _settings.WordView || before.PowerPointView != _settings.PowerPointView) _wantedView = GetDefaultView(document, _comparedPaths.Left);
        if (before.DifferenceColor != _settings.DifferenceColor || before.FullViewMode != _settings.FullViewMode) CloseFullView(); // 色とモードは、作り直さないと変わらない
        if (comparesAgain) return;
        if (_wantedView == DocumentViewKind.Full) _ = ShowFullViewAsync();
        else ShowSimpleView();
    }
}
