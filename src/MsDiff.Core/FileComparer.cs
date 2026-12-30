using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.Core;

/// <summary>処理の進み具合。</summary>
public enum CompareStep
{
    Reading,
    Comparing,
}

/// <summary>ファイル2つの種類を確かめ、読み込んで比べる。</summary>
public static class FileComparer
{
    /// <summary>対応している拡張子と種類。</summary>
    private static readonly Dictionary<string, FileKind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".xlsx"] = FileKind.Excel,
        [".xlsm"] = FileKind.Excel,
        [".xls"] = FileKind.Excel,
        [".docx"] = FileKind.Word,
        [".docm"] = FileKind.Word,
        [".pptx"] = FileKind.PowerPoint,
        [".pptm"] = FileKind.PowerPoint,
    };

    public static IEnumerable<string> SupportedExtensions => Kinds.Keys;

    public static FileKind GetKind(string path) =>
        Kinds.TryGetValue(Path.GetExtension(path), out var kind) ? kind : throw new CompareException(CompareError.UnsupportedExtension, path);

    public static async Task<FileComparison> CompareAsync(string leftPath, string rightPath, CompareOptions options,
        IReadOnlyCollection<SheetPair>? manualPairs = null, IProgress<CompareStep>? progress = null, CancellationToken cancel = default)
    {
        var kind = GetKind(leftPath);
        if (GetKind(rightPath) != kind) throw new CompareException(CompareError.KindMismatch);
        var contents = (options.ComparesFormats ? WorkbookContents.Formats : 0) | (options.ComparesShapes ? WorkbookContents.Shapes : 0);
        return kind switch
        {
            FileKind.Excel => await RunAsync(path => WorkbookReader.Read(path, contents, cancel),
                (left, right) => WorkbookComparer.Compare(left, right, options, manualPairs, cancel)).ConfigureAwait(false),
            FileKind.Word => await RunAsync(path => DocxReader.Read(path, cancel),
                (left, right) => DocumentComparer.Compare(left, right, options, cancel)).ConfigureAwait(false),
            _ => await RunAsync(path => PptxReader.Read(path, cancel),
                (left, right) => PresentationComparer.Compare(left, right, options, cancel)).ConfigureAwait(false),
        };

        async Task<FileComparison> RunAsync<T>(Func<string, T> read, Func<T, T, FileComparison> compare)
        {
            progress?.Report(CompareStep.Reading);
            var left = Task.Run(() => read(leftPath), cancel);
            var right = Task.Run(() => read(rightPath), cancel);
            await Task.WhenAll(left, right).ConfigureAwait(false);

            progress?.Report(CompareStep.Comparing);
            return await Task.Run(() => compare(left.Result, right.Result), cancel).ConfigureAwait(false);
        }
    }
}
