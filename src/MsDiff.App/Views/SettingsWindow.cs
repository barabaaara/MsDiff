using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MsDiff.App.Controls;
using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.App.Styles;

namespace MsDiff.App.Views;

/// <summary>設定画面。</summary>
public sealed class SettingsWindow : Window
{
    /// <summary>選びやすいように用意した色。</summary>
    private static readonly (string Name, uint Color)[] Colors =
        [("黄", DifferenceColors.Default), ("オレンジ", 0xFFFFB347), ("ピンク", 0xFFFF9EC4), ("緑", 0xFF9BDC6E), ("水色", 0xFF7FD3F2)];

    private readonly CheckBox _whitespace = new() { Name = "IgnoreWhitespace", Content = "空白と改行の違いを無視する" };
    private readonly CheckBox _case = new() { Name = "IgnoreCase", Content = "大文字と小文字の違いを無視する" };
    private readonly CheckBox _width = new() { Name = "IgnoreWidth", Content = "全角と半角の違いを無視する" };
    private readonly CheckBox _formulas = new() { Name = "ComparesFormulas", Content = "数式を比べる（番地のずれだけの違いは無視する）" };
    private readonly CheckBox _formats = new() { Name = "ComparesFormats", Content = "書式（文字の色、塗りつぶし、罫線など）を表示して比べる" };
    private readonly CheckBox _shapes = new() { Name = "ComparesShapes", Content = "図形の中の文字を表示して比べる" };
    private readonly ComboBox _wordView = CreateChoice("WordView", "簡易表示", "実物表示");
    private readonly ComboBox _powerPointView = CreateChoice("PowerPointView", "簡易表示", "実物表示");
    private readonly ComboBox _fullViewMode = CreateChoice("FullViewMode", "自動（Officeがあれば使う）", "Officeモード", "互換モード（Officeを使わない）");
    private readonly TextBox _color = new() { Name = "DifferenceColor", Width = 104, Margin = new Thickness(4, 0, 0, 0) };
    private readonly Border _sample = new() { Width = 32, Height = 32, CornerRadius = FluentStyles.MediumRadius, BorderThickness = new Thickness(1), BorderBrush = WpfDrawSurface.GetBrush(FluentColors.NeutralStroke1), Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _error = new() { Name = "ColorError", FontSize = FluentStyles.Caption, Foreground = WpfDrawSurface.GetBrush(FluentColors.StatusDangerForeground1), Margin = new Thickness(0, 4, 0, 0) };
    private readonly List<(Button Button, uint Color)> _swatches = [];
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        _settings = settings;
        Result = settings;
        Title = "設定";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        UseLayoutRounding = true;
        FontFamily = FluentStyles.FontFamily;
        FontSize = FluentStyles.Body;
        Background = WpfDrawSurface.GetBrush(FluentColors.NeutralBackground1);
        Foreground = WpfDrawSurface.GetBrush(FluentColors.NeutralForeground1);
        WindowCaption.SetColor(this, FluentColors.NeutralBackground1);

        (_whitespace.IsChecked, _case.IsChecked, _width.IsChecked) = (settings.IgnoreWhitespace, settings.IgnoreCase, settings.IgnoreWidth);
        (_formulas.IsChecked, _formats.IsChecked, _shapes.IsChecked) = (settings.ComparesFormulas, settings.ComparesFormats, settings.ComparesShapes);
        (_wordView.SelectedIndex, _powerPointView.SelectedIndex, _fullViewMode.SelectedIndex) = ((int)settings.WordView, (int)settings.PowerPointView, (int)settings.FullViewMode);
        Content = CreateContent();
        _color.TextChanged += (_, _) => UpdateSample();
        _color.Text = settings.DifferenceColor;
    }

    /// <summary>「保存」を押したときの設定。</summary>
    public AppSettings Result { get; private set; }

    private UIElement CreateContent()
    {
        var panel = new StackPanel { Margin = new Thickness(24, 4, 24, 24), MinWidth = 380 };
        AddTitle("比べ方");
        AddChecks(_whitespace, _case, _width);

        AddTitle("Excelで比べる内容");
        AddChecks(_formulas, _formats, _shapes);

        AddTitle("WordとPowerPointの表示");
        AddChoice("Word", _wordView);
        AddChoice("PowerPoint", _powerPointView);
        AddChoice("実物表示のモード", _fullViewMode);

        AddTitle("差分の色");
        var colors = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, color) in Colors)
        {
            var button = new Button { Width = 32, Height = 32, Margin = new Thickness(0, 0, 4, 0), Background = WpfDrawSurface.GetBrush(color), ToolTip = name };
            AutomationProperties.SetName(button, name);
            _swatches.Add((button, color));
            button.Click += (_, _) => _color.Text = DifferenceColors.Format(color);
            colors.Children.Add(button);
        }

        colors.Children.Add(_color);
        colors.Children.Add(_sample);
        panel.Children.Add(colors);
        panel.Children.Add(_error);

        var ok = new Button { Name = "Ok", Content = "保存", MinWidth = 96, IsDefault = true, Style = FluentStyles.PrimaryButton };
        var cancel = new Button { Name = "Cancel", Content = "キャンセル", MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        ok.Click += (_, _) => Accept();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        return panel;

        void AddChecks(params CheckBox[] boxes)
        {
            foreach (var box in boxes) panel.Children.Add(box);
        }

        void AddChoice(string text, ComboBox choice)
        {
            var label = new TextBlock { Text = text, Width = 144, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(choice, text);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8), Children = { label, choice } });
        }

        void AddTitle(string text) => panel.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 8) });
    }

    /// <param name="items">選択肢。設定の値と同じ順に並べる。</param>
    private static ComboBox CreateChoice(string name, params string[] items)
    {
        var choice = new ComboBox { Name = name, Width = 236 };
        foreach (var item in items) choice.Items.Add(item);
        return choice;
    }

    private void UpdateSample()
    {
        var isValid = DifferenceColors.TryParse(_color.Text, out var color);
        _sample.Background = isValid ? WpfDrawSurface.GetBrush(color) : Brushes.Transparent;

        // 選んでいる色を、太い枠で示す
        foreach (var (button, swatch) in _swatches)
        {
            var isSelected = isValid && swatch == color;
            button.BorderThickness = new Thickness(isSelected ? 2 : 1);
            button.BorderBrush = WpfDrawSurface.GetBrush(isSelected ? FluentColors.StrokeFocus2 : FluentColors.NeutralStroke1);
        }

        _error.Text = isValid ? "" : "色は #FFD800 のように、6桁の英数字で入力してください。";
    }

    private void Accept()
    {
        if (!DifferenceColors.TryParse(_color.Text, out var color)) return;
        Result = _settings with
        {
            IgnoreWhitespace = _whitespace.IsChecked == true,
            IgnoreCase = _case.IsChecked == true,
            IgnoreWidth = _width.IsChecked == true,
            ComparesFormulas = _formulas.IsChecked == true,
            ComparesFormats = _formats.IsChecked == true,
            ComparesShapes = _shapes.IsChecked == true,
            WordView = (DocumentViewKind)_wordView.SelectedIndex,
            PowerPointView = (DocumentViewKind)_powerPointView.SelectedIndex,
            FullViewMode = (FullViewMode)_fullViewMode.SelectedIndex,
            DifferenceColor = DifferenceColors.Format(color),
        };
        DialogResult = true;
    }
}
