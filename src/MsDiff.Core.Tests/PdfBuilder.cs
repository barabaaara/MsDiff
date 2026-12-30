using System.Globalization;
using System.Text;

namespace MsDiff.Core.Tests;

/// <summary>テスト用の、四角形だけのPDFを作る。</summary>
internal sealed class PdfBuilder
{
    private readonly List<(double Width, double Height, string Content)> _pages = [];

    /// <param name="content">ページに描く内容。<see cref="Fill"/> などで作る。</param>
    public PdfBuilder AddPage(double width, double height, params string[] content)
    {
        _pages.Add((width, height, string.Join('\n', content)));
        return this;
    }

    /// <summary>塗りつぶした四角形。位置は、ページの左上からの距離。</summary>
    public static string Fill(uint color, double x, double y, double width, double height, double pageHeight) =>
        string.Create(CultureInfo.InvariantCulture, $"{(color >> 16 & 255) / 255.0:F3} {(color >> 8 & 255) / 255.0:F3} {(color & 255) / 255.0:F3} rg {x} {pageHeight - y - height} {width} {height} re f");

    public string Save(TestFiles files, string name = "test.pdf")
    {
        var text = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        AddObject("<< /Type /Catalog /Pages 2 0 R >>");
        AddObject($"<< /Type /Pages /Count {_pages.Count} /Kids [{string.Join(' ', _pages.Select((_, i) => $"{3 + i * 2} 0 R"))}] >>");
        foreach (var (width, height, content) in _pages)
        {
            AddObject(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Contents {offsets.Count + 2} 0 R >>"));
            AddObject($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }

        var start = text.Length;
        text.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) text.Append($"{offset:D10} 00000 n \n");
        text.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        var path = files.GetPath(name);
        File.WriteAllText(path, text.ToString(), Encoding.ASCII);
        return path;

        void AddObject(string body)
        {
            offsets.Add(text.Length);
            text.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
    }
}
