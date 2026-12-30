using System.IO;
using System.Runtime.InteropServices;
using MsDiff.App.Rendering;

namespace MsDiff.App.Pdf;

/// <summary>塗りつぶされた図形。位置は、ページの左上からのポイント。</summary>
public readonly record struct FilledBox(uint Color, Box Box);

/// <summary>PDFのファイル1つ。すべてPdfThreadの上で使う。</summary>
public sealed class PdfDocument : IDisposable
{
    /// <summary>図形が入れ子になっている深さの上限。</summary>
    private const int MaxDepth = 8;

    private static readonly Lazy<bool> Initialized = new(() =>
    {
        Pdfium.FPDF_InitLibrary();
        return true;
    });

    private readonly PageSize[] _paperSizes;
    private nint _document;

    /// <param name="path">PDFのファイル。</param>
    /// <param name="usedSizes">紙のうち、左上から実際に使っている大きさ。紙の全体を使っているときはnull。</param>
    public PdfDocument(string path, IReadOnlyList<PageSize>? usedSizes = null)
    {
        _ = Initialized.Value;
        _document = Pdfium.FPDF_LoadDocument(path, 0);
        if (_document == 0) throw new InvalidDataException();
        _paperSizes = new PageSize[Pdfium.FPDF_GetPageCount(_document)];
        for (var i = 0; i < _paperSizes.Length; i++)
        {
            if (Pdfium.FPDF_GetPageSizeByIndexF(_document, i, out var size) == 0) throw new InvalidDataException();
            _paperSizes[i] = new PageSize(size.Width, size.Height);
        }

        if (usedSizes is not null && usedSizes.Count != _paperSizes.Length) throw new InvalidDataException();
        Pages = usedSizes ?? _paperSizes;
    }

    /// <summary>ページの大きさ。</summary>
    public IReadOnlyList<PageSize> Pages { get; }

    /// <summary>ページを画像にする。</summary>
    /// <param name="buffer">1画素4バイトの、書き込む場所。</param>
    /// <param name="scale">1ポイントを、何画素で描くか。</param>
    public void Render(int page, double scale, nint buffer, int width, int height, int stride) => UsePage(page, handle =>
    {
        var bitmap = Pdfium.FPDFBitmap_CreateEx(width, height, Pdfium.Bgrx, buffer, stride);
        if (bitmap == 0) throw new OutOfMemoryException();
        try
        {
            Pdfium.FPDFBitmap_FillRect(bitmap, 0, 0, width, height, new CULong(0xFFFFFFFF));
            var paper = _paperSizes[page];

            // 文字は濃淡だけで描く。色を使って細かく描く方法（FPDF_LCD_TEXT）は、小さい英数字の縁に色が見えるので使わない
            Pdfium.FPDF_RenderPageBitmap(bitmap, handle, 0, 0, (int)Math.Round(paper.Width * scale), (int)Math.Round(paper.Height * scale), 0, 0);
        }
        finally
        {
            Pdfium.FPDFBitmap_Destroy(bitmap);
        }

        return true;
    });

    /// <summary>単色で塗りつぶされた図形を、すべて探す。</summary>
    public IReadOnlyList<FilledBox> FindFills(int page) => UsePage(page, handle =>
    {
        var result = new List<FilledBox>();
        var height = _paperSizes[page].Height;
        var count = Pdfium.FPDFPage_CountObjects(handle);
        for (var i = 0; i < count; i++) Add(Pdfium.FPDFPage_GetObject(handle, i), Pdfium.Matrix.Identity, 0);
        return result;

        void Add(nint item, Pdfium.Matrix matrix, int depth)
        {
            switch (Pdfium.FPDFPageObj_GetType(item))
            {
                case Pdfium.FormObject when depth < MaxDepth: // いくつかの図形をまとめたもの
                    if (Pdfium.FPDFPageObj_GetMatrix(item, out var own) == 0) return;
                    var children = Pdfium.FPDFFormObj_CountObjects(item);
                    for (var i = 0; i < children; i++) Add(Pdfium.FPDFFormObj_GetObject(item, new CULong((uint)i)), own.Then(matrix), depth + 1);
                    break;
                case Pdfium.PathObject:
                    if (Pdfium.FPDFPath_GetDrawMode(item, out var fillMode, out _) == 0 || fillMode == 0) return;
                    if (Pdfium.FPDFPageObj_GetFillColor(item, out var red, out var green, out var blue, out _) == 0) return;
                    if (Pdfium.FPDFPageObj_GetBounds(item, out var left, out var bottom, out var right, out var top) == 0) return;
                    var (x1, y1) = matrix.Apply(left, bottom);
                    var (x2, y2) = matrix.Apply(right, top);
                    result.Add(new FilledBox((red << 16) | (green << 8) | blue, new Box(Math.Min(x1, x2), height - Math.Max(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1))));
                    break;
            }
        }
    });

    private T UsePage<T>(int page, Func<nint, T> use)
    {
        ObjectDisposedException.ThrowIf(_document == 0, this);
        var handle = Pdfium.FPDF_LoadPage(_document, page);
        if (handle == 0) throw new InvalidDataException();
        try
        {
            return use(handle);
        }
        finally
        {
            Pdfium.FPDF_ClosePage(handle);
        }
    }

    public void Dispose()
    {
        if (_document != 0) Pdfium.FPDF_CloseDocument(_document);
        _document = 0;
    }
}
