using System.Windows;
using System.Windows.Controls;
using MsDiff.App.Controls;
using MsDiff.App.Rendering;
using MsDiff.App.Styles;

namespace MsDiff.App.Views;

/// <summary>シートの見出しとスライドの一覧で、差分があることを示す印。</summary>
internal static class DifferenceMark
{
    /// <summary>印と文字を横に並べる。</summary>
    /// <param name="keepsSpace">印がないときも場所を空けて、文字の位置を揃えるか。</param>
    public static Panel CreateLabel(string text, bool isDifferent, bool keepsSpace = false)
    {
        var panel = new DockPanel();
        if (isDifferent || keepsSpace) panel.Children.Add(Create(isDifferent));
        panel.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis });
        return panel;
    }

    /// <summary>色の設定が変わったときに、印の色を付け直す。</summary>
    public static void Refresh(ListBox list)
    {
        foreach (var mark in list.Items.Cast<ListBoxItem>().Select(i => ((Panel)i.Content).Children[0]).OfType<Border>()) Paint(mark);
    }

    private static Border Create(bool isDifferent)
    {
        var mark = new Border
        {
            Width = 10,
            Height = 10,
            BorderThickness = new Thickness(1),
            CornerRadius = FluentStyles.SmallRadius,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = isDifferent ? Visibility.Visible : Visibility.Hidden,
        };
        Paint(mark);
        return mark;
    }

    private static void Paint(Border mark)
    {
        mark.Background = WpfDrawSurface.GetBrush(Theme.Difference.Strong);
        mark.BorderBrush = WpfDrawSurface.GetBrush(Theme.Difference.MarkOutline);
    }
}
