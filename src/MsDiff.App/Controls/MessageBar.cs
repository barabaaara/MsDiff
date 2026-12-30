using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MsDiff.App.Rendering;
using MsDiff.App.Styles;

namespace MsDiff.App.Controls;

/// <summary>画面の上に出す、知らせの帯。種類に合わせたアイコンと色を付ける。</summary>
public sealed class MessageBar : Border
{
    private readonly Icon _icon = new() { Margin = new Thickness(0, 6, 8, 6), VerticalAlignment = VerticalAlignment.Top };

    /// <param name="content">知らせの文。</param>
    /// <param name="buttons">右端に並べるボタン。</param>
    public MessageBar(UIElement content, params UIElement[] buttons)
    {
        BorderThickness = new Thickness(1);
        CornerRadius = FluentStyles.MediumRadius;
        Padding = new Thickness(11, 1, 3, 1);
        SetWarning(false);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        foreach (var button in buttons) actions.Children.Add(button);
        DockPanel.SetDock(actions, Dock.Right);
        Child = new DockPanel { Children = { _icon, actions, content } };
    }

    /// <summary>知らせるだけの帯か、注意が必要な帯かを決める。</summary>
    public void SetWarning(bool isWarning)
    {
        _icon.Shape = isWarning ? IconShapes.Warning : IconShapes.Info;
        TextElement.SetForeground(_icon, WpfDrawSurface.GetBrush(isWarning ? FluentColors.StatusWarningForeground3 : FluentColors.NeutralForeground3));
        Background = WpfDrawSurface.GetBrush(isWarning ? FluentColors.StatusWarningBackground1 : FluentColors.NeutralBackground3);
        BorderBrush = WpfDrawSurface.GetBrush(isWarning ? FluentColors.StatusWarningBorder1 : FluentColors.NeutralStroke1);
    }
}
