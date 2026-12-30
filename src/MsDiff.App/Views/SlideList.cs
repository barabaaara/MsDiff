using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MsDiff.App.Controls;
using MsDiff.App.Rendering;
using MsDiff.App.Styles;
using MsDiff.Core.Model;

namespace MsDiff.App.Views;

/// <summary>PowerPointのスライドの一覧。差分のあるスライドに印を付け、押すとそのスライドへ移動する。</summary>
public sealed class SlideList : ListBox
{
    private bool _isUpdating;

    public SlideList()
    {
        Name = "Slides";
        Focusable = false; // キー操作の相手を、比較の内容のままにする
        Style = FluentStyles.NavigationList; // 長いタイトルは、途中までを出す
        Background = WpfDrawSurface.GetBrush(FluentColors.NeutralBackground1);
        BorderBrush = WpfDrawSurface.GetBrush(FluentColors.NeutralStroke1);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(3);
        SelectionChanged += (_, _) =>
        {
            if (!_isUpdating && SelectedIndex >= 0) SlidePressed?.Invoke(SelectedIndex);
        };
    }

    /// <summary>スライドが選ばれた。値は、一覧の中での番号。</summary>
    public event Action<int>? SlidePressed;

    public void Show(IReadOnlyList<SlideComparison> slides) => Update(() =>
    {
        Items.Clear();
        for (var i = 0; i < slides.Count; i++) Items.Add(CreateItem(slides[i], i));
    });

    /// <summary>見えているスライドを、選んだ状態にする。</summary>
    public void Select(int index)
    {
        if (SelectedIndex == index) return;
        Update(() => SelectedIndex = index);
        ScrollIntoView(Items[index]);
    }

    /// <summary>画面の側から一覧を変えるときに、移動の操作と取り違えないようにする。</summary>
    private void Update(Action action)
    {
        _isUpdating = true;
        action();
        _isUpdating = false;
    }

    private ListBoxItem CreateItem(SlideComparison slide, int index)
    {
        var shown = (slide.Right ?? slide.Left)!;
        var title = shown.Title.Trim() is { Length: > 0 } text ? text.Replace('\n', ' ') : "（タイトルなし）";
        if (shown.IsHidden) title += "（非表示）";
        var sign = slide.Kind switch
        {
            ChangeKind.Added => "＋ ",
            ChangeKind.Deleted => "－ ",
            _ => "",
        };
        var item = new ListBoxItem
        {
            Content = DifferenceMark.CreateLabel($"{sign}{shown.Number}　{title}", slide.Kind != ChangeKind.Same, keepsSpace: true),
            Focusable = false,
            ToolTip = slide.Kind switch
            {
                ChangeKind.Added => $"{title}\n右のファイルだけにあるスライド",
                ChangeKind.Deleted => $"{title}\n左のファイルだけにあるスライド",
                _ => $"{title}\n左の{slide.Left!.Number}枚目と、右の{slide.Right!.Number}枚目",
            },
        };
        AutomationProperties.SetName(item, $"{shown.Number} {title}");

        // 選ばれているスライドをもう一度押したときも移動できるように、選択の変化ではなく、押したことを見る
        item.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            SlidePressed?.Invoke(index);
        };
        return item;
    }
}
