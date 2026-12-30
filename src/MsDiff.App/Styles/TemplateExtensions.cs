using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using MsDiff.App.Controls;

namespace MsDiff.App.Styles;

/// <summary>部品の見た目（テンプレート）を、C#で短く書くための補助。</summary>
internal static class TemplateExtensions
{
    /// <summary>値を決める。色（0xAARRGGBB）は、ブラシに変える。</summary>
    public static FrameworkElementFactory With(this FrameworkElementFactory part, DependencyProperty property, object value)
    {
        part.SetValue(property, ToValue(property, value));
        return part;
    }

    /// <summary>見た目を付ける部品の、同じ意味の値に合わせる。</summary>
    public static FrameworkElementFactory Follow(this FrameworkElementFactory part, DependencyProperty property, DependencyProperty? source = null)
    {
        part.SetValue(property, new TemplateBindingExtension(source ?? property));
        return part;
    }

    /// <summary>見た目を付ける部品の値と、互いに合わせる。</summary>
    public static FrameworkElementFactory Bind(this FrameworkElementFactory part, DependencyProperty property, DependencyProperty source, BindingMode mode = BindingMode.OneWay)
    {
        part.SetBinding(property, new Binding { Path = new PropertyPath(source), RelativeSource = RelativeSource.TemplatedParent, Mode = mode });
        return part;
    }

    public static FrameworkElementFactory Containing(this FrameworkElementFactory part, params FrameworkElementFactory[] children)
    {
        foreach (var child in children) part.AppendChild(child);
        return part;
    }

    public static ControlTemplate ToTemplate(this FrameworkElementFactory root, Type target, params TriggerBase[] triggers)
    {
        var template = new ControlTemplate(target) { VisualTree = root };
        foreach (var trigger in triggers) template.Triggers.Add(trigger);
        template.Seal();
        return template;
    }

    /// <summary>条件に合う間だけ、値を変える。</summary>
    /// <param name="changes">変える部品の名前（部品そのものならnull）、項目、値。</param>
    public static Trigger When(DependencyProperty property, object value, params (string? Part, DependencyProperty Property, object Value)[] changes)
    {
        var trigger = new Trigger { Property = property, Value = value };
        foreach (var (part, target, changed) in changes) trigger.Setters.Add(new Setter(target, ToValue(target, changed), part));
        return trigger;
    }

    public static Style CreateStyle(Type target, params (DependencyProperty Property, object? Value)[] values)
    {
        var style = new Style(target);
        foreach (var (property, value) in values) style.Setters.Add(new Setter(property, value is null ? null : ToValue(property, value)));
        return style;
    }

    private static object ToValue(DependencyProperty property, object value) =>
        value is uint color && property.PropertyType.IsAssignableFrom(typeof(SolidColorBrush)) ? WpfDrawSurface.GetBrush(color) : value;
}
