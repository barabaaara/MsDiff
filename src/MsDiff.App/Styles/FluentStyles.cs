using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using MsDiff.App.Controls;
using static MsDiff.App.Rendering.FluentColors;
using static MsDiff.App.Styles.TemplateExtensions;

namespace MsDiff.App.Styles;

/// <summary>
/// ボタンや入力欄などの、Fluent 2に合わせた見た目。アプリ全体に適用する。
/// 色、角の丸み、文字の大きさ、余白は、Fluent 2の決まりに従う。動きは、リモートデスクトップで軽く動くように付けない。
/// </summary>
public static class FluentStyles
{
    /// <summary>Fluent 2では、文字の種類ごとにWindows標準のフォントを使う。日本語では、これが標準になる。</summary>
    public static readonly FontFamily FontFamily = new("Yu Gothic UI");

    // 文字の大きさ
    public const double Caption = 12;
    public const double Body = 14;
    public const double Subtitle = 16;

    /// <summary>ボタンと入力欄の高さ。</summary>
    public const double ControlHeight = 32;

    // 角の丸み
    public static readonly CornerRadius SmallRadius = new(2);
    public static readonly CornerRadius MediumRadius = new(4);
    public static readonly CornerRadius LargeRadius = new(8);

    /// <summary>浮いた面（一覧、メニュー、説明）の周りに空ける、影のための場所。</summary>
    private const double ShadowSpace = 10;

    private static readonly Style FocusVisual = CreateStyle(typeof(Control), (Control.TemplateProperty, New<Rectangle>()
        .With(FrameworkElement.MarginProperty, new Thickness(-2)).With(Shape.StrokeProperty, StrokeFocus2).With(Shape.StrokeThicknessProperty, 2d)
        .With(Rectangle.RadiusXProperty, 5d).With(Rectangle.RadiusYProperty, 5d).ToTemplate(typeof(Control))));

    private static readonly ControlTemplate ButtonTemplate = New<Border>()
        .Follow(Border.BackgroundProperty, Control.BackgroundProperty).Follow(Border.BorderBrushProperty, Control.BorderBrushProperty)
        .Follow(Border.BorderThicknessProperty, Control.BorderThicknessProperty).Follow(Border.PaddingProperty, Control.PaddingProperty)
        .With(Border.CornerRadiusProperty, MediumRadius)
        .Containing(New<ContentPresenter>().Follow(FrameworkElement.HorizontalAlignmentProperty, Control.HorizontalContentAlignmentProperty)
            .Follow(FrameworkElement.VerticalAlignmentProperty, Control.VerticalContentAlignmentProperty))
        .ToTemplate(typeof(ButtonBase));

    private static readonly ButtonLook DisabledLook = new(NeutralBackgroundDisabled, NeutralStrokeDisabled, NeutralForegroundDisabled);

    private static readonly Style SecondaryButton = CreateButtonStyle(typeof(Button), new(NeutralBackground1, NeutralStroke1, NeutralForeground1),
        new(NeutralBackground1Hover, NeutralStroke1Hover, NeutralForeground1), new(NeutralBackground1Pressed, NeutralStroke1Pressed, NeutralForeground1), DisabledLook);

    /// <summary>画面で最も大事な操作のボタン。1つの画面に1つだけ使う。</summary>
    public static readonly Style PrimaryButton = CreateButtonStyle(typeof(Button), new(BrandBackground, BrandBackground, NeutralForegroundOnBrand),
        new(BrandBackgroundHover, BrandBackgroundHover, NeutralForegroundOnBrand), new(BrandBackgroundPressed, BrandBackgroundPressed, NeutralForegroundOnBrand), DisabledLook);

    /// <summary>枠のない、控えめなボタン。ツールバーのように、ボタンが多く並ぶ場所で使う。</summary>
    public static readonly Style SubtleButton = CreateSubtleButtonStyle(typeof(Button));

    /// <summary>押すたびに切り替わる、控えめなボタン。</summary>
    public static readonly Style SubtleToggleButton = CreateSubtleButtonStyle(typeof(ToggleButton));

    /// <summary>横に並べた見出し（シート）の一覧。</summary>
    public static readonly Style TabList = CreateListStyle(CreateTabStyle(), ScrollBarVisibility.Auto, ScrollBarVisibility.Disabled);

    /// <summary>縦に並べた移動先（スライド）の一覧。</summary>
    public static readonly Style NavigationList = CreateListStyle(CreateNavigationItemStyle(), ScrollBarVisibility.Disabled, ScrollBarVisibility.Auto);

    /// <summary>ボタンの1つの状態の色。</summary>
    private readonly record struct ButtonLook(uint Background, uint Border, uint Foreground);

    /// <summary>種類ごとの標準の見た目。</summary>
    public static ResourceDictionary CreateResources() => new()
    {
        [typeof(Button)] = SecondaryButton,
        [typeof(TextBox)] = CreateTextBoxStyle(),
        [typeof(ComboBox)] = CreateComboBoxStyle(),
        [typeof(ComboBoxItem)] = CreateComboBoxItemStyle(),
        [typeof(CheckBox)] = CreateCheckBoxStyle(),
        [typeof(ScrollBar)] = CreateScrollBarStyle(),
        [typeof(ToolTip)] = CreateToolTipStyle(),
        [typeof(ContextMenu)] = CreateContextMenuStyle(),
        [typeof(MenuItem)] = CreateMenuItemStyle(),
        [MenuItem.SeparatorStyleKey] = CreateStyle(typeof(Separator), (Control.TemplateProperty, New<Border>().With(FrameworkElement.HeightProperty, 1d)
            .With(FrameworkElement.MarginProperty, new Thickness(-4, 4, -4, 4)).With(Border.BackgroundProperty, NeutralStroke2).ToTemplate(typeof(Separator)))),
    };

    private static FrameworkElementFactory New<T>(string? name = null) where T : FrameworkElement => new(typeof(T), name);

    // ---- ボタン ----

    private static Style CreateButtonStyle(Type type, ButtonLook rest, ButtonLook hover, ButtonLook pressed, ButtonLook disabled, ButtonLook? selected = null)
    {
        var style = CreateStyle(type, (Control.TemplateProperty, ButtonTemplate), (FrameworkElement.FocusVisualStyleProperty, FocusVisual),
            (Control.BackgroundProperty, rest.Background), (Control.BorderBrushProperty, rest.Border), (Control.ForegroundProperty, rest.Foreground),
            (Control.BorderThicknessProperty, new Thickness(1)), (Control.PaddingProperty, new Thickness(11, 0, 11, 0)), (FrameworkElement.MinHeightProperty, ControlHeight),
            (Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center), (Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        Add(UIElement.IsMouseOverProperty, true, hover);
        if (selected is { } look) Add(ToggleButton.IsCheckedProperty, true, look);
        Add(ButtonBase.IsPressedProperty, true, pressed);
        Add(UIElement.IsEnabledProperty, false, disabled);
        style.Seal();
        return style;

        void Add(DependencyProperty property, bool value, ButtonLook look) => style.Triggers.Add(When(property, value,
            (null, Control.BackgroundProperty, look.Background), (null, Control.BorderBrushProperty, look.Border), (null, Control.ForegroundProperty, look.Foreground)));
    }

    private static Style CreateSubtleButtonStyle(Type type) => CreateButtonStyle(type, new(SubtleBackground, SubtleBackground, NeutralForeground2),
        new(SubtleBackgroundHover, SubtleBackgroundHover, NeutralForeground1), new(SubtleBackgroundPressed, SubtleBackgroundPressed, NeutralForeground1),
        new(SubtleBackground, SubtleBackground, NeutralForegroundDisabled),
        type == typeof(ToggleButton) ? new(SubtleBackgroundSelected, SubtleBackgroundSelected, NeutralForeground1) : null);

    // ---- 入力欄 ----

    /// <summary>入力欄の枠。下の線だけを濃くして、入力できることを示す。</summary>
    private static FrameworkElementFactory[] CreateFieldFrame() =>
    [
        New<Border>("Frame").Follow(Border.BackgroundProperty, Control.BackgroundProperty).With(Border.BorderBrushProperty, NeutralStroke1)
            .With(Border.BorderThicknessProperty, new Thickness(1)).With(Border.CornerRadiusProperty, MediumRadius),
        New<Border>("Line").With(FrameworkElement.HeightProperty, 1d).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom)
            .With(FrameworkElement.MarginProperty, new Thickness(3, 0, 3, 0)).With(Border.BackgroundProperty, NeutralStrokeAccessible),
    ];

    private static Trigger[] CreateFieldTriggers(DependencyProperty focused) =>
    [
        When(UIElement.IsMouseOverProperty, true, ("Frame", Border.BorderBrushProperty, NeutralStroke1Hover), ("Line", Border.BackgroundProperty, NeutralStrokeAccessibleHover)),
        When(focused, true, ("Line", Border.BackgroundProperty, CompoundBrandStroke), ("Line", FrameworkElement.HeightProperty, 2d), ("Line", FrameworkElement.MarginProperty, new Thickness(1, 0, 1, 0)),
            ("Line", Border.CornerRadiusProperty, new CornerRadius(0, 0, 3, 3))),
    ];

    /// <summary>1行の入力欄。Tagに文字を入れると、空のときの案内として出す。</summary>
    private static Style CreateTextBoxStyle()
    {
        var hint = New<TextBlock>("Hint").Bind(TextBlock.TextProperty, FrameworkElement.TagProperty).With(TextBlock.ForegroundProperty, NeutralForeground4)
            .With(FrameworkElement.MarginProperty, new Thickness(12, 0, 12, 0)).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center)
            .With(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis).With(UIElement.IsHitTestVisibleProperty, false).With(UIElement.VisibilityProperty, Visibility.Collapsed);
        var text = New<ScrollViewer>("PART_ContentHost").With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center).With(UIElement.FocusableProperty, false);
        var template = New<Grid>().Containing([.. CreateFieldFrame(), hint, text])
            .ToTemplate(typeof(TextBox), [.. CreateFieldTriggers(UIElement.IsKeyboardFocusedProperty), When(TextBox.TextProperty, "", ("Hint", UIElement.VisibilityProperty, Visibility.Visible))]);
        return CreateStyle(typeof(TextBox), (Control.TemplateProperty, template), (FrameworkElement.FocusVisualStyleProperty, null), (FrameworkElement.MinHeightProperty, ControlHeight),
            (Control.PaddingProperty, new Thickness(10, 0, 10, 0)), (Control.BackgroundProperty, NeutralBackground1), (Control.ForegroundProperty, NeutralForeground1),
            (TextBoxBase.SelectionBrushProperty, BrandBackground));
    }

    private static Style CreateComboBoxStyle()
    {
        // 全体を押せるように、何も描かないボタンを上に重ねる
        var opener = New<ToggleButton>().Bind(ToggleButton.IsCheckedProperty, ComboBox.IsDropDownOpenProperty, BindingMode.TwoWay).With(ButtonBase.ClickModeProperty, ClickMode.Press)
            .With(UIElement.FocusableProperty, false).With(Control.TemplateProperty, New<Border>().With(Border.BackgroundProperty, SubtleBackground).ToTemplate(typeof(ToggleButton)));
        var selected = New<ContentPresenter>().Follow(ContentPresenter.ContentProperty, ComboBox.SelectionBoxItemProperty).Follow(ContentPresenter.ContentTemplateProperty, ComboBox.SelectionBoxItemTemplateProperty)
            .With(FrameworkElement.MarginProperty, new Thickness(12, 0, 34, 0)).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center).With(UIElement.IsHitTestVisibleProperty, false);
        var arrow = CreateIcon("Arrow", IconShapes.ChevronDown).With(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right)
            .With(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0)).With(TextElement.ForegroundProperty, NeutralForeground3);
        var list = New<ScrollViewer>().Follow(FrameworkElement.MaxHeightProperty, ComboBox.MaxDropDownHeightProperty).With(UIElement.FocusableProperty, false)
            .Containing(New<ItemsPresenter>().With(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Contained));
        var popup = New<Popup>("PART_Popup").Bind(Popup.IsOpenProperty, ComboBox.IsDropDownOpenProperty).With(Popup.AllowsTransparencyProperty, true).With(Popup.PlacementProperty, PlacementMode.Bottom)
            .With(Popup.VerticalOffsetProperty, 4d).With(UIElement.FocusableProperty, false)
            .Containing(CreateFloatingSurface(list, surface => surface.Bind(FrameworkElement.MinWidthProperty, FrameworkElement.ActualWidthProperty)));
        var template = New<Grid>().Containing([.. CreateFieldFrame(), opener, selected, arrow, popup]).ToTemplate(typeof(ComboBox), CreateFieldTriggers(UIElement.IsKeyboardFocusWithinProperty));
        return CreateStyle(typeof(ComboBox), (Control.TemplateProperty, template), (FrameworkElement.FocusVisualStyleProperty, null), (FrameworkElement.MinHeightProperty, ControlHeight),
            (Control.BackgroundProperty, NeutralBackground1), (Control.ForegroundProperty, NeutralForeground1), (ComboBox.MaxDropDownHeightProperty, 480d));
    }

    private static Style CreateComboBoxItemStyle()
    {
        var mark = CreateIcon("Mark", IconShapes.Checkmark).With(UIElement.VisibilityProperty, Visibility.Hidden);
        var template = CreateItemRow(mark, New<ContentPresenter>().With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center)).ToTemplate(typeof(ComboBoxItem),
            When(Selector.IsSelectedProperty, true, ("Mark", UIElement.VisibilityProperty, Visibility.Visible)),
            When(ComboBoxItem.IsHighlightedProperty, true, ("Row", Border.BackgroundProperty, SubtleBackgroundHover)));
        return CreateStyle(typeof(ComboBoxItem), (Control.TemplateProperty, template), (FrameworkElement.FocusVisualStyleProperty, null), (Control.ForegroundProperty, NeutralForeground1));
    }

    private static Style CreateCheckBoxStyle()
    {
        var box = New<Border>("Box").With(FrameworkElement.WidthProperty, 16d).With(FrameworkElement.HeightProperty, 16d).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center)
            .With(Border.BackgroundProperty, NeutralBackground1).With(Border.BorderBrushProperty, NeutralStrokeAccessible).With(Border.BorderThicknessProperty, new Thickness(1)).With(Border.CornerRadiusProperty, SmallRadius)
            .Containing(CreateIcon("Mark", IconShapes.Checkmark, 12).With(TextElement.ForegroundProperty, NeutralForegroundOnBrand).With(UIElement.VisibilityProperty, Visibility.Hidden));
        var template = New<DockPanel>().With(Panel.BackgroundProperty, SubtleBackground)
            .Containing(box, New<ContentPresenter>().With(FrameworkElement.MarginProperty, new Thickness(8, 0, 0, 0)).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center))
            .ToTemplate(typeof(CheckBox),
                When(UIElement.IsMouseOverProperty, true, ("Box", Border.BorderBrushProperty, NeutralStrokeAccessibleHover)),
                When(ToggleButton.IsCheckedProperty, true, ("Box", Border.BackgroundProperty, BrandBackground), ("Box", Border.BorderBrushProperty, BrandBackground), ("Mark", UIElement.VisibilityProperty, Visibility.Visible)));
        return CreateStyle(typeof(CheckBox), (Control.TemplateProperty, template), (FrameworkElement.FocusVisualStyleProperty, FocusVisual), (FrameworkElement.MinHeightProperty, 28d),
            (FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left), (Control.ForegroundProperty, NeutralForeground1));
    }

    // ---- 一覧 ----

    private static Style CreateListStyle(Style itemStyle, ScrollBarVisibility horizontal, ScrollBarVisibility vertical)
    {
        var template = New<Border>().Follow(Border.BackgroundProperty, Control.BackgroundProperty).Follow(Border.BorderBrushProperty, Control.BorderBrushProperty)
            .Follow(Border.BorderThicknessProperty, Control.BorderThicknessProperty).Follow(Border.PaddingProperty, Control.PaddingProperty).With(Border.CornerRadiusProperty, MediumRadius)
            .Containing(New<ScrollViewer>().With(UIElement.FocusableProperty, false).With(ScrollViewer.HorizontalScrollBarVisibilityProperty, horizontal)
                .With(ScrollViewer.VerticalScrollBarVisibilityProperty, vertical).Follow(ScrollViewer.CanContentScrollProperty)
                .Containing(New<ItemsPresenter>()))
            .ToTemplate(typeof(ListBox));
        return CreateStyle(typeof(ListBox), (Control.TemplateProperty, template), (ItemsControl.ItemContainerStyleProperty, itemStyle), (Control.BorderThicknessProperty, new Thickness(0)),
            (Control.BackgroundProperty, SubtleBackground), (Control.ForegroundProperty, NeutralForeground2));
    }

    /// <summary>シートの見出し。選んだものの下に、強調する色の線を付ける。</summary>
    private static Style CreateTabStyle()
    {
        var line = New<Border>("Line").With(FrameworkElement.HeightProperty, 3d).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom)
            .With(FrameworkElement.MarginProperty, new Thickness(10, 0, 10, 0)).With(Border.CornerRadiusProperty, new CornerRadius(1.5));
        var template = New<Grid>().With(Panel.BackgroundProperty, SubtleBackground)
            .Containing(New<ContentPresenter>().Follow(FrameworkElement.MarginProperty, Control.PaddingProperty).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center), line)
            .ToTemplate(typeof(ListBoxItem),
                When(UIElement.IsMouseOverProperty, true, ("Line", Border.BackgroundProperty, NeutralStroke1Hover), (null, Control.ForegroundProperty, NeutralForeground1)),
                When(ListBoxItem.IsSelectedProperty, true, ("Line", Border.BackgroundProperty, CompoundBrandStroke), (null, Control.ForegroundProperty, NeutralForeground1)));
        return CreateStyle(typeof(ListBoxItem), (Control.TemplateProperty, template), (FrameworkElement.FocusVisualStyleProperty, FocusVisual), (FrameworkElement.HeightProperty, 36d), (Control.PaddingProperty, new Thickness(10, 0, 10, 0)));
    }

    /// <summary>スライドの一覧の項目。選んだものは背景を濃くし、左に強調する色の線を付ける。</summary>
    private static Style CreateNavigationItemStyle()
    {
        var line = New<Border>("Line").With(FrameworkElement.WidthProperty, 3d).With(FrameworkElement.HeightProperty, 16d).With(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left)
            .With(Border.CornerRadiusProperty, new CornerRadius(1.5));
        var template = New<Border>("Row").With(Border.BackgroundProperty, SubtleBackground).With(Border.CornerRadiusProperty, MediumRadius)
            .Containing(New<Grid>().Containing(New<ContentPresenter>().Follow(FrameworkElement.MarginProperty, Control.PaddingProperty).With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center), line))
            .ToTemplate(typeof(ListBoxItem),
                When(UIElement.IsMouseOverProperty, true, ("Row", Border.BackgroundProperty, SubtleBackgroundHover), (null, Control.ForegroundProperty, NeutralForeground1)),
                When(ListBoxItem.IsSelectedProperty, true, ("Row", Border.BackgroundProperty, SubtleBackgroundSelected), ("Line", Border.BackgroundProperty, CompoundBrandStroke), (null, Control.ForegroundProperty, NeutralForeground1)));
        return CreateStyle(typeof(ListBoxItem), (Control.TemplateProperty, template), (FrameworkElement.HeightProperty, 28d), (Control.PaddingProperty, new Thickness(12, 0, 8, 0)));
    }

    // ---- スクロールバー ----

    private static Style CreateScrollBarStyle()
    {
        const double size = 12;
        var style = CreateStyle(typeof(ScrollBar), (Control.TemplateProperty, CreateTemplate(Orientation.Vertical)), (FrameworkElement.WidthProperty, size), (FrameworkElement.MinWidthProperty, size),
            (UIElement.FocusableProperty, false));
        style.Triggers.Add(When(ScrollBar.OrientationProperty, Orientation.Horizontal, (null, Control.TemplateProperty, CreateTemplate(Orientation.Horizontal)), (null, FrameworkElement.WidthProperty, double.NaN),
            (null, FrameworkElement.MinWidthProperty, 0d), (null, FrameworkElement.HeightProperty, size), (null, FrameworkElement.MinHeightProperty, size)));
        return style;

        static ControlTemplate CreateTemplate(Orientation orientation) => New<Border>().With(Border.BackgroundProperty, SubtleBackground)
            .Containing(New<ScrollTrack>("PART_Track").With(Track.OrientationProperty, orientation).With(Track.IsDirectionReversedProperty, orientation == Orientation.Vertical)).ToTemplate(typeof(ScrollBar));
    }

    // ---- 浮いた面 ----

    /// <summary>影の付いた白い面。影の計算で文字がぼやけないように、影は別の面に付ける。</summary>
    private static FrameworkElementFactory CreateFloatingSurface(FrameworkElementFactory content, Action<FrameworkElementFactory>? adjust = null, Thickness? padding = null)
    {
        var shadow = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 3, Direction = 270, Opacity = 0.2 };
        shadow.Freeze();
        var surface = New<Border>().With(Border.BackgroundProperty, NeutralBackground1).With(Border.BorderBrushProperty, NeutralStroke2).With(Border.BorderThicknessProperty, new Thickness(1))
            .With(Border.CornerRadiusProperty, MediumRadius).With(Border.PaddingProperty, padding ?? new Thickness(4)).Containing(content);
        adjust?.Invoke(surface);
        return New<Grid>().With(FrameworkElement.MarginProperty, new Thickness(ShadowSpace))
            .Containing(New<Border>().With(Border.BackgroundProperty, NeutralBackground1).With(Border.CornerRadiusProperty, MediumRadius).With(UIElement.EffectProperty, shadow), surface);
    }

    /// <summary>一覧やメニューの1行。左に印、その右に内容を置く。</summary>
    private static FrameworkElementFactory CreateItemRow(FrameworkElementFactory mark, params FrameworkElementFactory[] contents) =>
        New<Border>("Row").With(FrameworkElement.MinHeightProperty, ControlHeight).With(Border.PaddingProperty, new Thickness(8, 0, 8, 0)).With(Border.BackgroundProperty, SubtleBackground).With(Border.CornerRadiusProperty, MediumRadius)
            .Containing(New<DockPanel>().Containing([mark.With(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0)), .. contents]));

    private static FrameworkElementFactory CreateIcon(string name, IconShape shape, double size = 16) =>
        New<Icon>(name).With(Icon.ShapeProperty, shape).With(FrameworkElement.WidthProperty, size).With(FrameworkElement.HeightProperty, size);

    private static Style CreateToolTipStyle()
    {
        var text = New<TextBlock>().With(TextBlock.TextWrappingProperty, TextWrapping.Wrap).With(FrameworkElement.MaxWidthProperty, 320d);
        text.SetBinding(TextBlock.TextProperty, new Binding());
        return CreateStyle(typeof(ToolTip), (Control.TemplateProperty, CreateFloatingSurface(New<ContentPresenter>(), padding: new Thickness(11, 5, 11, 7)).ToTemplate(typeof(ToolTip))),
            (ContentControl.ContentTemplateProperty, new DataTemplate { VisualTree = text }), (Control.FontFamilyProperty, FontFamily), (Control.FontSizeProperty, Caption), (Control.ForegroundProperty, NeutralForeground1),
            (ToolTip.HasDropShadowProperty, false));
    }

    private static Style CreateContextMenuStyle() => CreateStyle(typeof(ContextMenu), (Control.TemplateProperty, CreateFloatingSurface(CreateMenuList()).ToTemplate(typeof(ContextMenu))),
        (Control.FontFamilyProperty, FontFamily), (Control.FontSizeProperty, Body), (Control.ForegroundProperty, NeutralForeground1), (ContextMenu.HasDropShadowProperty, false),
        (ContextMenu.HorizontalOffsetProperty, -ShadowSpace), (ContextMenu.VerticalOffsetProperty, -ShadowSpace));

    private static FrameworkElementFactory CreateMenuList() => New<ScrollViewer>().With(FrameworkElement.MaxHeightProperty, 480d).With(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto).With(UIElement.FocusableProperty, false)
        .Containing(New<ItemsPresenter>().With(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle).With(KeyboardNavigation.TabNavigationProperty, KeyboardNavigationMode.Cycle));

    private static Style CreateMenuItemStyle()
    {
        var mark = CreateIcon("Mark", IconShapes.Checkmark).With(UIElement.VisibilityProperty, Visibility.Hidden);
        var arrow = CreateIcon("Arrow", IconShapes.ChevronRight).With(DockPanel.DockProperty, Dock.Right).With(FrameworkElement.MarginProperty, new Thickness(16, 0, 0, 0)).With(UIElement.VisibilityProperty, Visibility.Collapsed);
        var header = New<ContentPresenter>().With(ContentPresenter.ContentSourceProperty, "Header").With(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var popup = New<Popup>("PART_Popup").Bind(Popup.IsOpenProperty, MenuItem.IsSubmenuOpenProperty).With(Popup.AllowsTransparencyProperty, true).With(Popup.PlacementProperty, PlacementMode.Right)
            .With(Popup.HorizontalOffsetProperty, 5d).With(Popup.VerticalOffsetProperty, -5d).With(UIElement.FocusableProperty, false).Containing(CreateFloatingSurface(CreateMenuList()));
        var template = New<Grid>().Containing(CreateItemRow(mark, arrow, header), popup).ToTemplate(typeof(MenuItem),
            When(MenuItem.IsCheckedProperty, true, ("Mark", UIElement.VisibilityProperty, Visibility.Visible)),
            When(MenuItem.RoleProperty, MenuItemRole.SubmenuHeader, ("Arrow", UIElement.VisibilityProperty, Visibility.Visible)),
            When(MenuItem.IsHighlightedProperty, true, ("Row", Border.BackgroundProperty, SubtleBackgroundHover)),
            When(UIElement.IsEnabledProperty, false, (null, Control.ForegroundProperty, NeutralForegroundDisabled)));
        return CreateStyle(typeof(MenuItem), (Control.TemplateProperty, template), (FrameworkElement.FocusVisualStyleProperty, null), (Control.ForegroundProperty, NeutralForeground1));
    }
}
