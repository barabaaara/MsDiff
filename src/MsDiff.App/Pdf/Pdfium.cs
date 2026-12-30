using System.Runtime.InteropServices;

namespace MsDiff.App.Pdf;

/// <summary>
/// PDFium（ChromeのPDF表示に使われている部品）の、使う機能だけの呼び出し。
/// 同時に呼び出せないので、必ずPdfThreadの上で使う。
/// </summary>
internal static class Pdfium
{
    private const string Library = "pdfium";

    /// <summary>1画素4バイトで、透明度のない形式。</summary>
    public const int Bgrx = 3;

    public const int PathObject = 2;
    public const int FormObject = 5;

    [DllImport(Library)]
    public static extern void FPDF_InitLibrary();

    [DllImport(Library)]
    public static extern nint FPDF_LoadDocument([MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint password);

    [DllImport(Library)]
    public static extern void FPDF_CloseDocument(nint document);

    [DllImport(Library)]
    public static extern int FPDF_GetPageCount(nint document);

    [DllImport(Library)]
    public static extern int FPDF_GetPageSizeByIndexF(nint document, int index, out SizeF size);

    [DllImport(Library)]
    public static extern nint FPDF_LoadPage(nint document, int index);

    [DllImport(Library)]
    public static extern void FPDF_ClosePage(nint page);

    [DllImport(Library)]
    public static extern nint FPDFBitmap_CreateEx(int width, int height, int format, nint buffer, int stride);

    [DllImport(Library)]
    public static extern int FPDFBitmap_FillRect(nint bitmap, int left, int top, int width, int height, CULong color);

    [DllImport(Library)]
    public static extern void FPDFBitmap_Destroy(nint bitmap);

    [DllImport(Library)]
    public static extern void FPDF_RenderPageBitmap(nint bitmap, nint page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

    [DllImport(Library)]
    public static extern int FPDFPage_CountObjects(nint page);

    [DllImport(Library)]
    public static extern nint FPDFPage_GetObject(nint page, int index);

    [DllImport(Library)]
    public static extern int FPDFPageObj_GetType(nint pageObject);

    [DllImport(Library)]
    public static extern int FPDFPageObj_GetFillColor(nint pageObject, out uint red, out uint green, out uint blue, out uint alpha);

    [DllImport(Library)]
    public static extern int FPDFPageObj_GetBounds(nint pageObject, out float left, out float bottom, out float right, out float top);

    [DllImport(Library)]
    public static extern int FPDFPageObj_GetMatrix(nint pageObject, out Matrix matrix);

    [DllImport(Library)]
    public static extern int FPDFPath_GetDrawMode(nint path, out int fillMode, out int hasStroke);

    [DllImport(Library)]
    public static extern int FPDFFormObj_CountObjects(nint form);

    [DllImport(Library)]
    public static extern nint FPDFFormObj_GetObject(nint form, CULong index);

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF
    {
        public float Width;
        public float Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Matrix
    {
        public float A, B, C, D, E, F;

        public static Matrix Identity => new() { A = 1, D = 1 };

        /// <summary>この変換の後に、別の変換を行う。</summary>
        public readonly Matrix Then(Matrix next) => new()
        {
            A = A * next.A + B * next.C,
            B = A * next.B + B * next.D,
            C = C * next.A + D * next.C,
            D = C * next.B + D * next.D,
            E = E * next.A + F * next.C + next.E,
            F = E * next.B + F * next.D + next.F,
        };

        public readonly (double X, double Y) Apply(double x, double y) => (A * x + C * y + E, B * x + D * y + F);
    }
}
