using System.IO;
using MsDiff.App.Pdf;
using MsDiff.App.Rendering;
using MsDiff.App.Services;
using MsDiff.Core;
using MsDiff.Core.Marking;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.App.FullView;

/// <summary>実物表示の準備の、進み具合。</summary>
public enum FullViewStep
{
    Marking,
    ConvertingWithOffice,
    ConvertingWithBrowser,
    Locating,
}

/// <summary>比較結果をもとに、色を付けた作業用コピーを作り、PDFにして、差分の位置を求める。</summary>
public static class FullViewBuilder
{
    private static readonly Side[] Sides = [Side.Left, Side.Right];

    /// <param name="color">差分の色（0xRRGGBB）。</param>
    public static async Task<FullViewContent> CreateAsync(DocumentComparison document, (string Left, string Right) paths, FullViewMode mode, uint color,
        IProgress<FullViewStep> progress, CancellationToken cancel)
    {
        var kind = FileComparer.GetKind(paths.Left);
        var folder = await Task.Run(WorkFolder.Create, cancel);
        try
        {
            progress.Report(FullViewStep.Marking);
            var plans = await Task.Run(() => Sides.Select(side => MarkPlan.Create(document, side, usesAnchors: kind == FileKind.Word)).ToArray(), cancel);
            var marks = await Task.WhenAll(Sides.Select(side => Task.Run(() =>
            {
                var source = side == Side.Left ? paths.Left : paths.Right;
                return MarkedCopy.Create(source, Path.Combine(folder, GetName(side, Path.GetExtension(source))), kind, plans[(int)side], color, cancel);
            }, cancel)));

            var officeError = default(FullViewError?);
            if (mode != FullViewMode.Compatible)
            {
                try
                {
                    if (!OfficeConverter.IsInstalled(kind)) throw new FullViewException(FullViewError.OfficeNotInstalled);
                    progress.Report(FullViewStep.ConvertingWithOffice);
                    var files = Sides.Select(side => (Path.Combine(folder, GetSource(side)), Path.Combine(folder, GetName(side, "-office.pdf")))).ToList();
                    await OfficeConverter.ConvertAsync(kind, files, cancel);
                    return await LoadAsync(isCompatible: false, "-office.pdf", null);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    officeError = ex is FullViewException { Error: var error } ? error : FullViewError.OfficeFailed;
                    if (officeError != FullViewError.OfficeNotInstalled) Log.Error("Officeモード", ex);
                }
            }

            try
            {
                progress.Report(FullViewStep.ConvertingWithBrowser);
                var sizes = await CompatibleConverter.ConvertAsync(kind, folder, [.. Sides.Select(side => (GetSource(side), GetName(side, "-web.pdf")))], cancel);
                return await LoadAsync(isCompatible: true, "-web.pdf", sizes);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new FullViewException(ex is FullViewException { Error: var error } ? error : FullViewError.BrowserFailed, ex, officeError);
            }

            string GetSource(Side side) => GetName(side, Path.GetExtension(side == Side.Left ? paths.Left : paths.Right));

            async Task<FullViewContent> LoadAsync(bool isCompatible, string suffix, IReadOnlyList<PageSize>[]? usedSizes)
            {
                progress.Report(FullViewStep.Locating);
                var documents = new List<PdfDocument>();
                try
                {
                    var sides = new List<PageSide>();
                    foreach (var side in Sides)
                    {
                        cancel.ThrowIfCancellationRequested();
                        sides.Add(await PdfThread.RunAsync(() =>
                        {
                            var pdf = new PdfDocument(Path.Combine(folder, GetName(side, suffix)), usedSizes?[(int)side]);
                            documents.Add(pdf);
                            var fills = Enumerable.Range(0, pdf.Pages.Count).Select(pdf.FindFills).ToList();
                            return MarkFinder.Find(pdf.Pages, fills, marks[(int)side], document.Differences.Length, plans[(int)side].IsRepeated);
                        }));
                    }

                    return new FullViewContent(new PageComparison(document, sides[0], sides[1]), documents[0], documents[1], isCompatible, officeError, folder);
                }
                catch
                {
                    await PdfThread.RunAsync(() =>
                    {
                        documents.ForEach(d => d.Dispose());
                        return true;
                    });
                    throw;
                }
            }
        }
        catch
        {
            _ = DeleteAsync(folder);
            throw;
        }

        static string GetName(Side side, string suffix) => (side == Side.Left ? "left" : "right") + suffix;
    }

    /// <summary>作業用のフォルダを消す。中止した後もOfficeが使っていることがあるので、終わるまで待つ。</summary>
    private static async Task DeleteAsync(string folder)
    {
        await OfficeConverter.WaitAsync().ConfigureAwait(false);
        await Task.Run(() => WorkFolder.Delete(folder)).ConfigureAwait(false);
    }

    /// <summary>終了するときに、残っている変換が終わるのを待ち、一時ファイルを消す。</summary>
    public static void Shutdown()
    {
        OfficeConverter.WaitAsync().Wait(TimeSpan.FromMinutes(3));
        WorkFolder.Close();
    }
}
