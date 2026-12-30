using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>文書の見えている範囲だけを描く。段落は折り返し、表はセルの枠を付ける。</summary>
public sealed class DocumentPainter(DocumentComparison document, CompareOptions options, DocumentLayout layout)
{
    private readonly TextDiffer _differ = new(options);
    private readonly Dictionary<(Side, int), CellChange[]> _changes = [];

    /// <summary>違うセルの、違う文字の範囲。</summary>
    /// <param name="IsWhole">セルや段落の全体が違うか。</param>
    private readonly record struct CellChange(int Cell, IReadOnlyList<TextRange> Ranges, bool IsWhole);

    /// <summary>1回の描画で使う値。</summary>
    private readonly record struct View(IDrawSurface Surface, Side Side, Box Pane, double OriginY);

    public void Draw(IDrawSurface surface, Side side, Box pane, GridState state)
    {
        if (pane.Width <= 0 || pane.Height <= 0) return;
        surface.PushClip(pane);
        surface.Fill(Theme.Background, pane);
        if (layout.RowCount > 0)
        {
            var view = new View(surface, side, pane, pane.Y - state.ScrollY);
            var last = layout.FindRow(state.ScrollY + pane.Height - 0.01);
            for (var row = layout.FindRow(state.ScrollY); row <= last; row++) DrawRow(view, row);
            if (state.Current is { } current) DrawFrame(view, GetRowsBox(view, current.StartRow, current.StartRow + current.RowCount - 1));
            if (state.Selection is { } selection) DrawSelection(view, selection);
        }

        surface.PopClip();
    }

    private Box GetRowsBox(in View view, int first, int last)
    {
        var (x, width) = layout.GetArea(view.Pane.Width);
        var top = layout.GetRowTop(first);
        return new Box(view.Pane.X + x, view.OriginY + top, width, layout.GetRowTop(last + 1) - top);
    }

    private void DrawRow(in View view, int row)
    {
        var box = GetRowsBox(view, row, row);
        if (document.GetItem(view.Side, row) is not { } item)
        {
            view.Surface.Fill(Theme.Filler, box);
            return;
        }

        var kind = document.Rows[row].Kind;
        var isOneSided = kind is ChangeKind.Added or ChangeKind.Deleted;
        if (item is { Kind: DocItemKind.Label, IsInShape: false } or { Kind: DocItemKind.Slide }) view.Surface.Fill(Theme.Header, box);
        if (isOneSided || (kind == ChangeKind.Modified && item.Kind != DocItemKind.TableRow)) view.Surface.Fill(Theme.Difference.Pale, box);

        var cells = layout.GetCells(view.Side, row);
        if (kind == ChangeKind.Modified) DrawChanges(view, row, item, cells, box);
        if (item.Kind == DocItemKind.TableRow) DrawBorders(view, row, cells, box);
        else if (item is { IsInShape: true, Kind: DocItemKind.Paragraph }) DrawShapeBar(view, box);
        if (item.Kind == DocItemKind.Slide) view.Surface.Line(Theme.HeaderLine, box.X, box.Y + layout.Pixel, box.Right, box.Y + layout.Pixel);
        foreach (var cell in cells) DrawText(view, item, cell, box);
    }

    // ---- 違う部分 ----

    private void DrawChanges(in View view, int row, DocItem item, DocCellLayout[] cells, Box box)
    {
        foreach (var change in GetChanges(view.Side, row))
        {
            var cell = cells[change.Cell];
            var area = new Box(view.Pane.X + cell.X, box.Y, cell.Width, box.Height);
            if (item.Kind == DocItemKind.TableRow) view.Surface.Fill(change.IsWhole ? Theme.Difference.Strong : Theme.Difference.Pale, area);
            if (change.IsWhole && item.Kind == DocItemKind.TableRow) continue;

            view.Surface.PushClip(area);
            var height = layout.GetLineHeight(item);
            for (var i = 0; i < cell.Lines.Count; i++)
            {
                var top = box.Y + cell.TextY + i * height;
                if (top + height < view.Pane.Y || top > view.Pane.Bottom) continue;
                var line = cell.Lines[i];
                foreach (var range in change.Ranges)
                {
                    int start = Math.Max(range.Start, line.Start) - line.Start, end = Math.Min(range.End, line.Start + line.Text.Length) - line.Start;
                    if (start >= end) continue;
                    var (from, to) = layout.MeasureRange(item, line, start, end);
                    view.Surface.Fill(Theme.Difference.Strong, new Box(view.Pane.X + cell.TextX + from, top + layout.Pixel, to - from, height - 2 * layout.Pixel));
                }
            }

            view.Surface.PopClip();
        }
    }

    private CellChange[] GetChanges(Side side, int row)
    {
        if (_changes.TryGetValue((side, row), out var changes)) return changes;
        if (_changes.Count > 5_000) _changes.Clear();

        var match = document.MatchCells(row)!;
        var item = document.GetItem(side, row)!;
        var other = document.GetItem(side == Side.Left ? Side.Right : Side.Left, row)!;
        return _changes[(side, row)] = [.. match.GetChanged(side).Select(cell =>
        {
            var text = item.Cells[cell].Text;
            var partner = match.GetPartner(side, cell);
            if (partner < 0) return new CellChange(cell, [], true);
            var difference = side == Side.Left ? _differ.Compare(text, other.Cells[partner].Text).Left : _differ.Compare(other.Cells[partner].Text, text).Right;
            return new CellChange(cell, difference, text.Length == 0 || difference.Sum(r => r.Length) == text.Length);
        })];
    }

    // ---- 枠と文字 ----

    private void DrawBorders(in View view, int row, DocCellLayout[] cells, Box box)
    {
        var first = view.Pane.X + cells[0].X;
        var last = view.Pane.X + cells[^1].X + cells[^1].Width;
        if (row == 0 || document.GetItem(view.Side, row - 1)?.Kind != DocItemKind.TableRow) view.Surface.Line(Theme.TableLine, first, box.Y + layout.Pixel, last, box.Y + layout.Pixel);
        view.Surface.Line(Theme.TableLine, first, box.Bottom, last, box.Bottom);
        view.Surface.Line(Theme.TableLine, first + layout.Pixel, box.Y, first + layout.Pixel, box.Bottom);
        foreach (var cell in cells)
        {
            var x = view.Pane.X + cell.X + cell.Width;
            view.Surface.Line(Theme.TableLine, x, box.Y, x, box.Bottom);
        }
    }

    /// <summary>図形の中の文字であることを示す縦線。</summary>
    private void DrawShapeBar(in View view, Box box) => view.Surface.Fill(Theme.HeaderLine, new Box(box.X + layout.Snap(8 * layout.Zoom), box.Y, layout.Snap(2), box.Height));

    private void DrawText(in View view, DocItem item, DocCellLayout cell, Box box)
    {
        var height = layout.GetLineHeight(item);
        var size = layout.GetFontSize(item);
        var color = item.Kind == DocItemKind.Label ? Theme.HeaderText : Theme.Text;
        for (var i = 0; i < cell.Lines.Count; i++)
        {
            var top = box.Y + cell.TextY + i * height;
            if (top + height < view.Pane.Y || top > view.Pane.Bottom) continue;
            var line = cell.Lines[i];
            if (line.Number is { Length: > 0 } number) view.Surface.Text(number, view.Pane.X + cell.TextX, top, height, size, Theme.NumberText, bold: DocumentLayout.IsBold(item));
            for (var start = 0; start < line.Text.Length;) // タブで区切って、それぞれの位置に描く
            {
                var end = line.Text.IndexOf('\t', start);
                if (end < 0) end = line.Text.Length;
                if (end > start)
                {
                    var x = view.Pane.X + cell.TextX + layout.MeasureRange(item, line, start, start).Start;
                    view.Surface.Text(start == 0 && end == line.Text.Length ? line.Text : line.Text[start..end], x, top, height, size, color, bold: DocumentLayout.IsBold(item));
                }

                start = end + 1;
            }
        }
    }

    // ---- 選択 ----

    /// <summary>1つだけ選んだときは左右の両方に枠を付け、範囲を選んだときは選んだ側に色を重ねる。</summary>
    private void DrawSelection(in View view, CellRange range)
    {
        if (!range.IsSingle)
        {
            if (range.Side != view.Side) return;
            var area = GetRowsBox(view, range.Top, range.Bottom);
            view.Surface.Fill(Theme.Selection, Clip(view, area));
            DrawFrame(view, area);
            return;
        }

        var box = GetRowsBox(view, range.Top, range.Top);
        var cell = view.Side == range.Side || document.MatchCells(range.Top) is not { } match ? range.Left : match.GetPartner(range.Side, range.Left);
        var cells = layout.GetCells(view.Side, range.Top);
        if (cell >= 0 && cell < cells.Length) DrawFrame(view, new Box(view.Pane.X + cells[cell].X, box.Y, cells[cell].Width, box.Height));
    }

    private static Box Clip(in View view, Box box)
    {
        double top = Math.Max(box.Y, view.Pane.Y - 10), bottom = Math.Min(box.Bottom, view.Pane.Bottom + 10);
        return box with { Y = top, Height = Math.Max(0, bottom - top) };
    }

    private void DrawFrame(in View view, Box box)
    {
        var thickness = layout.Snap(2);
        box = Clip(view, box);
        view.Surface.Fill(Theme.Current, new Box(box.X, box.Y, box.Width, thickness));
        view.Surface.Fill(Theme.Current, new Box(box.X, box.Bottom - thickness, box.Width, thickness));
        view.Surface.Fill(Theme.Current, new Box(box.X, box.Y, thickness, box.Height));
        view.Surface.Fill(Theme.Current, new Box(box.Right - thickness, box.Y, thickness, box.Height));
    }

    /// <summary>選んだ範囲の文字。1つのセルだけならその文字、それ以外は項目ごとに改行する。</summary>
    public string CreateText(CellRange range)
    {
        if (range.IsSingle) return document.GetItem(range.Side, range.Top) is { } item && range.Left < item.Cells.Count ? item.Cells[range.Left].Text : "";
        return string.Join("\r\n", Enumerable.Range(range.Top, range.Bottom - range.Top + 1)
            .Select(row => document.GetItem(range.Side, row)).OfType<DocItem>().Where(i => i.Kind != DocItemKind.Label).Select(i => i.Text.Replace("\n", "\r\n")));
    }
}
