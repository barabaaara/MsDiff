using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>Excelのファイルを、拡張子ではなく中身で新旧の形式を見分けて読む。</summary>
public static class WorkbookReader
{
    public static Workbook Read(string path, WorkbookContents contents = WorkbookContents.Shapes, CancellationToken cancel = default) =>
        IsZip(path) ? XlsxReader.Read(path, contents, cancel) : XlsReader.Read(path, cancel); // パスワード付きの.xlsxも、旧形式と同じ入れ物に入っている

    private static bool IsZip(string path)
    {
        using var stream = OfficePackage.OpenFile(path);
        return stream.ReadByte() == 'P' && stream.ReadByte() == 'K';
    }
}
