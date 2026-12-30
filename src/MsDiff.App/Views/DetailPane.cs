using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MsDiff.App.Controls;
using MsDiff.App.Rendering;
using MsDiff.App.Styles;

namespace MsDiff.App.Views;

/// <summary>選んだセルの全文を左右に並べ、違う文字に色を付ける（詳細欄）。</summary>
public sealed class DetailPane : Grid
{
    private (SidePane Left, SidePane Right)? _sides;

    public DetailPane()
    {
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        ColumnDefinitions.Add(new ColumnDefinition());
    }

    /// <summary>左右の欄を作る。時間のかかる部品（RichTextBox）を使うので、起動が終わってから呼ぶ。</summary>
    public void Prepare() => GetSides();

    private (SidePane Left, SidePane Right) GetSides()
    {
        if (_sides is { } sides) return sides;
        sides = (new SidePane("LeftDetail"), new SidePane("RightDetail"));
        SetColumn(sides.Right, 2);
        Children.Add(sides.Left);
        Children.Add(sides.Right);
        _sides = sides;
        return sides;
    }

    public void Show(CellDetailSide left, CellDetailSide right)
    {
        var sides = GetSides();
        sides.Left.Show(left);
        sides.Right.Show(right);
    }

    public void Clear()
    {
        if (_sides is not null) Show(new CellDetailSide("", "", []), new CellDetailSide("", "", []));
    }

    private sealed class SidePane : Border
    {
        private readonly TextBlock _title = new()
        {
            FontSize = FluentStyles.Caption,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfDrawSurface.GetBrush(FluentColors.NeutralForeground3),
            Margin = new Thickness(11, 7, 11, 3),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        private readonly RichTextBox _text = new()
        {
            IsReadOnly = true,
            IsUndoEnabled = false,
            BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = FluentStyles.Body,
            Foreground = WpfDrawSurface.GetBrush(FluentColors.NeutralForeground1),
            Background = Brushes.Transparent,
            Padding = new Thickness(7, 0, 0, 4),
        };

        private CellDetailSide? _shown;

        public SidePane(string name)
        {
            _title.Name = name + "Title";
            _text.Name = name;
            _text.Document.PagePadding = new Thickness(4, 0, 4, 0);
            Background = WpfDrawSurface.GetBrush(FluentColors.NeutralBackground1);
            BorderBrush = WpfDrawSurface.GetBrush(FluentColors.NeutralStroke1);
            BorderThickness = new Thickness(1);
            CornerRadius = FluentStyles.MediumRadius;
            DockPanel.SetDock(_title, Dock.Top);
            Child = new DockPanel { Children = { _title, _text } };
        }

        public void Show(CellDetailSide detail)
        {
            if (_shown == detail) return;
            _shown = detail;
            _title.Text = detail.Title;

            var paragraph = new Paragraph { Margin = new Thickness(0) };
            var position = 0;
            foreach (var range in detail.Ranges)
            {
                Add(detail.Text[position..range.Start], isDifferent: false);
                Add(detail.Text[range.Start..range.End], isDifferent: true);
                position = range.End;
            }

            Add(detail.Text[position..], isDifferent: false);

            // 文書（Document）ごと差し替えると、WPFの制約で、読み上げソフトや自動テストには前の文字が見えたままになる。中身だけを入れ替える
            _text.Document.Blocks.Clear();
            _text.Document.Blocks.Add(paragraph);
            _text.ScrollToHome();

            void Add(string text, bool isDifferent)
            {
                var lines = text.Split('\n');
                for (var i = 0; i < lines.Length; i++)
                {
                    if (i > 0)
                    {
                        // 改行だけの違いも分かるように、記号を付ける
                        if (isDifferent) paragraph.Inlines.Add(Mark(new Run("↵")));
                        paragraph.Inlines.Add(new LineBreak());
                    }

                    if (lines[i].Length > 0) paragraph.Inlines.Add(isDifferent ? Mark(new Run(lines[i])) : new Run(lines[i]));
                }
            }

            static Run Mark(Run run)
            {
                run.Background = WpfDrawSurface.GetBrush(Theme.Difference.Strong);
                return run;
            }
        }

        /// <summary>色の設定が変わったときに、次の表示で作り直す。</summary>
        public void Reset() => _shown = null;
    }

    /// <summary>色の設定が変わったときに、次の表示で作り直す。</summary>
    public void Reset()
    {
        _sides?.Left.Reset();
        _sides?.Right.Reset();
    }
}
