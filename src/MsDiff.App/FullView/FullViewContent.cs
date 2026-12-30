using MsDiff.App.Pdf;
using MsDiff.App.Rendering;
using MsDiff.Core.Model;

namespace MsDiff.App.FullView;

/// <summary>実物表示の準備ができた、2つのファイル。</summary>
/// <param name="IsCompatible">互換モードで作ったか。</param>
/// <param name="OfficeError">Officeモードを使えずに互換モードにしたとき、その理由。</param>
public sealed record FullViewContent(PageComparison Pages, PdfDocument Left, PdfDocument Right, bool IsCompatible, FullViewError? OfficeError, string Folder)
{
    public PdfDocument GetDocument(Side side) => side == Side.Left ? Left : Right;

    /// <summary>PDFを閉じ、一時ファイルを消す。描いている途中のページがあれば、終わってから閉じる。</summary>
    public async Task CloseAsync()
    {
        await PdfThread.RunAsync(() =>
        {
            Left.Dispose();
            Right.Dispose();
            return true;
        });
        await Task.Run(() => Services.WorkFolder.Delete(Folder));
    }
}
