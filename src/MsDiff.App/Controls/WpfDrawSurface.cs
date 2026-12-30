using System.Globalization;
using System.Windows;
using System.Windows.Media;
using MsDiff.App.Rendering;

namespace MsDiff.App.Controls;

/// <summary>WPFの画面に描く。文字は、文字の並びを直接指定する速い方法（GlyphRun）で描く。</summary>
public sealed class WpfDrawSurface : IDrawSurface
{
    private static readonly FontFamily Family = new("Yu Gothic UI, Meiryo UI, Segoe UI");
    private static readonly Typeface Normal = new(Family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(Family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Italic = new(Family, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal);
    private static readonly GlyphTypeface? NormalGlyphs = FindGlyphs(FontWeights.Normal);

    /// <summary>太字のフォントは、起動を遅くしないように、使うときに読み込む。</summary>
    private static readonly Lazy<GlyphTypeface?> BoldGlyphs = new(() => FindGlyphs(FontWeights.Bold));
    private static readonly Dictionary<uint, SolidColorBrush> Brushes = [];

    private readonly Dictionary<(string Text, double Size, bool IsBold), GlyphText?> _glyphTexts = [];
    private readonly Dictionary<(int CodePoint, bool IsBold), double> _advances = [];
    private DrawingContext? _context;
    private double _pixelsPerDip = 1;

    private sealed record GlyphText(ushort[] Indices, double[] Widths);

    /// <summary>描く相手を切り替える。OnRenderの最初に呼ぶ。</summary>
    public void Begin(DrawingContext context, double pixelsPerDip)
    {
        _context = context;
        _pixelsPerDip = pixelsPerDip;
    }

    private DrawingContext Context => _context ?? throw new InvalidOperationException("描画の準備ができていない");

    private static GlyphTypeface? FindGlyphs(FontWeight weight)
    {
        foreach (var name in new[] { "Yu Gothic UI", "Meiryo UI", "Segoe UI" })
        {
            if (new Typeface(new FontFamily(name), FontStyles.Normal, weight, FontStretches.Normal).TryGetGlyphTypeface(out var glyphs)) return glyphs;
        }

        return null;
    }

    public static SolidColorBrush GetBrush(uint color)
    {
        if (Brushes.TryGetValue(color, out var brush)) return brush;
        brush = new SolidColorBrush(Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color));
        brush.Freeze();
        return Brushes[color] = brush;
    }

    public void Fill(uint color, Box box)
    {
        if (box is { Width: > 0, Height: > 0 }) Context.DrawRectangle(GetBrush(color), null, new Rect(box.X, box.Y, box.Width, box.Height));
    }

    public void Line(uint color, double x1, double y1, double x2, double y2)
    {
        // 線の位置をピクセルに合わせるため、1ピクセル幅の四角として塗る
        var pixel = 1 / _pixelsPerDip;
        Fill(color, x1 == x2 ? new Box(x1 - pixel, y1, pixel, y2 - y1) : new Box(x1, y1 - pixel, x2 - x1, pixel));
    }

    public void Slash(uint color, double x1, double y1, double x2, double y2, double thickness) =>
        Context.DrawLine(new Pen(GetBrush(color), thickness), new Point(x1, y1), new Point(x2, y2));

    public void Text(string text, double x, double top, double height, double size, uint color, bool italic = false, bool bold = false)
    {
        if (text.Length == 0) return;
        if (!italic && GetGlyphs(bold) is { } glyphs && GetGlyphText(glyphs, text, size, bold) is { } run)
        {
            var baseline = Snap(top + (height - glyphs.Height * size) / 2 + glyphs.Baseline * size);
            Context.DrawGlyphRun(GetBrush(color), new GlyphRun(glyphs, 0, false, size, (float)_pixelsPerDip, run.Indices,
                new Point(Snap(x), baseline), run.Widths, null, null, null, null, null, null));
            return;
        }

        var formatted = Format(text, italic ? Italic : bold ? Bold : Normal, size, GetBrush(color));
        Context.DrawText(formatted, new Point(x, top + (height - formatted.Height) / 2));
    }

    private static GlyphTypeface? GetGlyphs(bool bold) => bold ? BoldGlyphs.Value : NormalGlyphs;

    public double GetAdvance(int codePoint, bool bold = false)
    {
        if (GetGlyphs(bold) is { } glyphs && glyphs.CharacterToGlyphMap.TryGetValue(codePoint, out var index)) return glyphs.AdvanceWidths[index];
        if (_advances.TryGetValue((codePoint, bold), out var advance)) return advance;
        var text = codePoint is >= 0xD800 and <= 0xDFFF ? "?" : char.ConvertFromUtf32(codePoint);
        return _advances[(codePoint, bold)] = Format(text, bold ? Bold : Normal, 100, System.Windows.Media.Brushes.Black).WidthIncludingTrailingWhitespace / 100;
    }

    public void PushClip(Box box) => Context.PushClip(new RectangleGeometry(new Rect(box.X, box.Y, Math.Max(0, box.Width), Math.Max(0, box.Height))));

    public void PopClip() => Context.Pop();

    private double Snap(double value) => Math.Round(value * _pixelsPerDip) / _pixelsPerDip;

    private FormattedText Format(string text, Typeface typeface, double size, Brush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush, _pixelsPerDip);

    /// <summary>文字の並びを作る。フォントにない文字を含むときはnullを返す。</summary>
    private GlyphText? GetGlyphText(GlyphTypeface glyphs, string text, double size, bool bold)
    {
        if (_glyphTexts.TryGetValue((text, size, bold), out var cached)) return cached;
        if (_glyphTexts.Count > 20_000) _glyphTexts.Clear();
        return _glyphTexts[(text, size, bold)] = Create();

        GlyphText? Create()
        {
            var indices = new List<ushort>(text.Length);
            var widths = new List<double>(text.Length);
            foreach (var rune in text.EnumerateRunes())
            {
                if (!glyphs.CharacterToGlyphMap.TryGetValue(rune.Value, out var index)) return null;
                indices.Add(index);
                widths.Add(glyphs.AdvanceWidths[index] * size);
            }

            return new GlyphText([.. indices], [.. widths]);
        }
    }
}
