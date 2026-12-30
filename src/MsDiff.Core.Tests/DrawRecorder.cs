using MsDiff.App.Rendering;

namespace MsDiff.Core.Tests;

/// <summary>描いた内容を記録するだけの、画面のない描き先。英数字は半角、それ以外は全角の幅とする。</summary>
internal sealed class DrawRecorder : IDrawSurface
{
    public List<(uint Color, Box Box)> Fills { get; } = [];
    public List<(string Text, double X, double Top, bool IsBold, uint Color)> Texts { get; } = [];
    public List<uint> Slashes { get; } = [];
    public int ClipDepth { get; private set; }

    public void Fill(uint color, Box box) => Fills.Add((color, box));
    public void Line(uint color, double x1, double y1, double x2, double y2) { }
    public void Slash(uint color, double x1, double y1, double x2, double y2, double thickness) => Slashes.Add(color);
    public void Text(string text, double x, double top, double height, double size, uint color, bool italic, bool bold) => Texts.Add((text, x, top, bold, color));
    public double GetAdvance(int codePoint, bool bold = false) => GetWidth(codePoint);
    public void PushClip(Box box) => ClipDepth++;
    public void PopClip() => ClipDepth--;

    public static double GetWidth(int codePoint) => codePoint < 0x250 ? 0.5 : 1;
}
