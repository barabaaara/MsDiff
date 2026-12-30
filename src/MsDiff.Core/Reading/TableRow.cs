using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>WordとPowerPointの、表の行の作り方。</summary>
internal static class TableRow
{
    /// <param name="cells">セルと、横に結合した列の数。</param>
    /// <param name="columns">表の列の幅。分かれば、その割合で並べる。分からなければ等分する。</param>
    public static DocItem Create(IReadOnlyList<(DocCell Cell, int Span)> cells, IReadOnlyList<double> columns)
    {
        var spans = cells.Sum(c => c.Span);
        var total = columns.Sum();
        var usesColumns = total > 0 && spans <= columns.Count;
        var column = 0;
        var result = new List<DocCell>();
        foreach (var (cell, span) in cells)
        {
            result.Add(cell with { Width = usesColumns ? columns.Skip(column).Take(span).Sum() / total : (double)span / spans });
            column += span;
        }

        return new DocItem(DocItemKind.TableRow, result);
    }
}
