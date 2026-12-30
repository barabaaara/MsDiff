using MsDiff.Core.Diff;
using MsDiff.Core.Model;
using MsDiff.Core.Reading;

namespace MsDiff.App.Rendering;

/// <summary>選んだセルの範囲。左右を揃えた行と列の番号で表し、終わりを含む。</summary>
/// <param name="Shape">図形を選んだときの、<see cref="SheetComparison.Shapes"/> の番号。それ以外では-1。</param>
public readonly record struct CellRange(Side Side, int Top, int Left, int Bottom, int Right, int Shape = -1)
{
    public bool IsSingle => Top == Bottom && Left == Right;

    /// <summary>2つのセルを角とする範囲を作る。</summary>
    public static CellRange Between(Side side, (int Row, int Column) from, (int Row, int Column) to) => new(side,
        Math.Min(from.Row, to.Row), Math.Min(from.Column, to.Column), Math.Max(from.Row, to.Row), Math.Max(from.Column, to.Column));
}

/// <summary>表の表示状態。</summary>
/// <param name="Current">枠で囲む、現在の差分。</param>
/// <param name="Selection">選択範囲。1つだけのときは、左右の両方に枠を付ける。</param>
public readonly record struct GridState(double ScrollX, double ScrollY, Difference? Current = null, CellRange? Selection = null);

/// <summary>表の見えている範囲だけを描く。スクロールのたびに呼ばれるので、軽さを優先する。</summary>
public sealed partial class GridPainter
{
    private const double Padding = 3;
    private const double LineSpacing = 1.35;

    private readonly SheetComparison _sheet;
    private readonly WorkbookComparison _book;
    private readonly CellFormatter _leftFormatter;
    private readonly CellFormatter _rightFormatter;
    private readonly Dictionary<(Side, int Row, int Column), string> _texts = [];
    private readonly Dictionary<int, CellChange[]> _changes = [];
    private readonly CompareOptions _options;

    /// <summary>ファイルの書式（文字の色、塗りつぶし、罫線など）も描くか。</summary>
    private readonly bool _showsFormats;

    public GridPainter(WorkbookComparison book, SheetComparison sheet, GridLayout layout, CompareOptions? options = null)
    {
        _book = book;
        _sheet = sheet;
        _options = options ?? CompareOptions.Default;
        _showsFormats = book.ComparesFormats;
        Layout = layout;
        _leftFormatter = new CellFormatter(book.Left);
        _rightFormatter = new CellFormatter(book.Right);
    }

    public GridLayout Layout { get; }

    /// <summary>表のうち、行番号と列記号を除いた部分。</summary>
    public Box GetBody(Box pane) => new(pane.X + Layout.HeaderWidth, pane.Y + Layout.HeaderHeight,
        Math.Max(0, pane.Width - Layout.HeaderWidth), Math.Max(0, pane.Height - Layout.HeaderHeight));

    /// <summary>1行の中の、違いのあるセル。同じ行を何度も描くので、計算結果を使い回す。</summary>
    public CellChange[] GetChanges(int row)
    {
        if (_changes.TryGetValue(row, out var changes)) return changes;
        if (_changes.Count > 10_000) _changes.Clear();
        return _changes[row] = _sheet.FindChanges(row);
    }

    public void Draw(IDrawSurface surface, TextFitter fitter, Side side, Box pane, GridState state)
    {
        var (scrollX, scrollY, current, selection) = state;
        if (pane.Width <= 0 || pane.Height <= 0) return;
        surface.PushClip(pane);
        surface.Fill(Theme.Background, pane);

        var body = GetBody(pane);
        if (Layout.RowCount > 0 && Layout.ColumnCount > 0 && body is { Width: > 0, Height: > 0 })
        {
            var view = new View(surface, fitter, side, body, body.X - scrollX, body.Y - scrollY,
                Layout.FindRow(scrollY), Layout.FindRow(scrollY + body.Height - 0.01),
                Layout.FindColumn(scrollX), Layout.FindColumn(scrollX + body.Width - 0.01));

            surface.PushClip(body);
            DrawBackgrounds(view);
            DrawGridLines(view);
            if (_showsFormats) DrawFills(view);
            var covered = DrawMerges(view);
            for (var row = view.FirstRow; row <= view.LastRow; row++) DrawRowTexts(view, row, covered);
            if (_showsFormats)
            {
                DrawBorders(view, covered);
                DrawFormatMarks(view, covered);
            }

            DrawShapes(view);
            if (current is { } difference) DrawCurrent(view, difference);
            if (selection is { } range && (range.IsSingle || range.Side == side)) DrawSelection(view, range);
            surface.PopClip();
            DrawHeaders(view, pane);
        }
        else DrawEmptyHeaders(surface, pane);

        surface.PopClip();
    }

    /// <summary>1回の描画で使う値。行と列の範囲は、終わりを含む。</summary>
    private readonly record struct View(IDrawSurface Surface, TextFitter Fitter, Side Side, Box Body, double OriginX, double OriginY,
        int FirstRow, int LastRow, int FirstColumn, int LastColumn);

    private Box GetCellBox(in View view, int top, int left, int bottom, int right)
    {
        var x = Layout.GetColumnLeft(left);
        var y = Layout.GetRowTop(top);
        return new Box(view.OriginX + x, view.OriginY + y, Layout.GetColumnLeft(right + 1) - x, Layout.GetRowTop(bottom + 1) - y);
    }

    private void DrawBackgrounds(in View view)
    {
        for (var row = view.FirstRow; row <= view.LastRow; row++)
        {
            var item = _sheet.Rows[row];
            var line = GetCellBox(view, row, view.FirstColumn, row, view.LastColumn);
            if (item.GetIndex(view.Side) < 0)
            {
                view.Surface.Fill(Theme.Filler, line);
                continue;
            }

            if (item.Kind is ChangeKind.Added or ChangeKind.Deleted) view.Surface.Fill(Theme.Difference.Pale, line);
            foreach (var (column, kinds) in GetChanges(row))
            {
                if (column >= view.FirstColumn && column <= view.LastColumn && IsStrong(kinds)) view.Surface.Fill(Theme.Difference.Strong, GetCellBox(view, row, column, row, column));
            }
        }

        // 片側にしかない列
        for (var column = view.FirstColumn; column <= view.LastColumn; column++)
        {
            var item = _sheet.Columns[column];
            if (item.Kind == ChangeKind.Same) continue;
            view.Surface.Fill(item.GetIndex(view.Side) < 0 ? Theme.Filler : Theme.Difference.Pale, GetCellBox(view, view.FirstRow, column, view.LastRow, column));
        }
    }

    private void DrawGridLines(in View view)
    {
        var area = GetCellBox(view, view.FirstRow, view.FirstColumn, view.LastRow, view.LastColumn);
        for (var row = view.FirstRow; row <= view.LastRow; row++)
        {
            var y = view.OriginY + Layout.GetRowTop(row + 1);
            view.Surface.Line(Theme.GridLine, area.X, y, area.Right, y);
        }

        for (var column = view.FirstColumn; column <= view.LastColumn; column++)
        {
            var x = view.OriginX + Layout.GetColumnLeft(column + 1);
            view.Surface.Line(Theme.GridLine, x, area.Y, x, area.Bottom);
        }
    }

    /// <summary>セル全体に濃い色を付ける違いか。書式だけの違いは、書式が見えるように枠で示す。</summary>
    private static bool IsStrong(CellChanges kinds) => (kinds & (CellChanges.Value | CellChanges.Formula)) != 0;

    /// <summary>結合セルを1つの枠として描き、個別に描かなくてよいセルと、それを含む結合セルの一覧を返す。</summary>
    private Dictionary<(int Row, int Column), MergeBox>? DrawMerges(in View view)
    {
        Dictionary<(int, int), MergeBox>? covered = null;
        foreach (var merge in Layout.GetMerges(view.Side))
        {
            if (merge.Top > view.LastRow) break; // 上端の順に並んでいる
            if (merge.Bottom < view.FirstRow || merge.Right < view.FirstColumn || merge.Left > view.LastColumn) continue;

            covered ??= [];
            for (var row = Math.Max(merge.Top, view.FirstRow); row <= Math.Min(merge.Bottom, view.LastRow); row++)
            {
                for (var column = Math.Max(merge.Left, view.FirstColumn); column <= Math.Min(merge.Right, view.LastColumn); column++) covered[(row, column)] = merge;
            }

            var box = GetCellBox(view, merge.Top, merge.Left, merge.Bottom, merge.Right);
            view.Surface.Fill(GetCellColor(view.Side, merge.Top, merge.Left), box);
            view.Surface.Line(Theme.GridLine, box.X, box.Bottom, box.Right, box.Bottom);
            view.Surface.Line(Theme.GridLine, box.Right, box.Y, box.Right, box.Bottom);
            if (GetCell(view.Side, merge.Top, merge.Left) is { IsEmpty: false } cell) DrawText(view, cell, merge.Top, box, box.Width);
        }

        return covered;
    }

    private uint GetCellColor(Side side, int row, int column)
    {
        if (_sheet.Rows[row].Kind is ChangeKind.Added or ChangeKind.Deleted || _sheet.Columns[column].Kind != ChangeKind.Same) return Theme.Difference.Pale;
        if (HasStrongColor(row, column)) return Theme.Difference.Strong;
        return _showsFormats && GetStyle(side, row, column).Fill.Color is not 0 and var fill ? fill : Theme.Background;
    }

    private bool HasStrongColor(int row, int column) => Array.Exists(GetChanges(row), c => c.Column == column && IsStrong(c.Kinds));

    private Cell GetCell(Side side, int row, int column)
    {
        var sheetRow = _sheet.Rows[row].GetIndex(side);
        var sheetColumn = _sheet.Columns[column].GetIndex(side);
        return sheetRow < 0 || sheetColumn < 0 ? default : _sheet.GetSheet(side)!.GetRow(sheetRow).GetCell(sheetColumn);
    }

    private void DrawRowTexts(in View view, int row, Dictionary<(int Row, int Column), MergeBox>? covered)
    {
        // 左に隠れた列の文字が、見えている範囲まではみ出していることがある
        for (var column = view.FirstColumn - 1; column >= 0 && covered?.ContainsKey((row, view.FirstColumn)) != true; column--)
        {
            if (GetCell(view.Side, row, column) is not { IsEmpty: false } hidden) continue;
            if (hidden.Kind == CellKind.Text && !IsMerged(view.Side, row, column)) DrawSingleCell(view, hidden, row, column, covered);
            break;
        }

        for (var column = view.FirstColumn; column <= view.LastColumn; column++)
        {
            if (covered?.ContainsKey((row, column)) == true) continue;
            if (GetCell(view.Side, row, column) is { IsEmpty: false } cell) DrawSingleCell(view, cell, row, column, covered);
        }
    }

    private bool IsMerged(Side side, int row, int column) => FindMerge(side, row, column) is not null;

    /// <summary>セルを含む結合セルを探す。</summary>
    public MergeBox? FindMerge(Side side, int row, int column)
    {
        foreach (var merge in Layout.GetMerges(side))
        {
            if (merge.Top > row) break; // 上端の順に並んでいる
            if (row <= merge.Bottom && column >= merge.Left && column <= merge.Right) return merge;
        }

        return null;
    }

    /// <summary>範囲の中の文字を、Excelに貼り付けられるタブ区切りにする。反対側にしかない行と列は含めない。</summary>
    public string CreateTabSeparatedText(CellRange range)
    {
        if (range.Shape >= 0) return _sheet.Shapes[range.Shape].GetShape(range.Side)?.Text.Replace("\n", "\r\n") ?? "";
        var rows = Enumerable.Range(range.Top, range.Bottom - range.Top + 1).Where(r => _sheet.Rows[r].GetIndex(range.Side) >= 0);
        var columns = Enumerable.Range(range.Left, range.Right - range.Left + 1).Where(c => _sheet.Columns[c].GetIndex(range.Side) >= 0).ToArray();
        var formatter = range.Side == Side.Left ? _leftFormatter : _rightFormatter;
        return string.Join("\r\n", rows.Select(row => string.Join('\t', columns.Select(column => Quote(formatter.Format(GetCell(range.Side, row, column)))))));

        // 改行やタブを含む文字は、引用符で囲まないと別のセルに分かれてしまう
        static string Quote(string text) => text.AsSpan().ContainsAny("\t\n\"") ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    private void DrawSingleCell(in View view, in Cell cell, int row, int column, Dictionary<(int Row, int Column), MergeBox>? covered)
    {
        var box = GetCellBox(view, row, column, row, column);
        var available = box.Width;
        var style = _book.GetWorkbook(view.Side).GetStyle(cell.Style);
        if (cell.Kind == CellKind.Text && !style.WrapText && style.Alignment != CellAlignment.Right)
        {
            // 文字列は、右側の空いたセルにはみ出して表示する
            var text = GetText(view.Side, cell, row);
            var needed = (_showsFormats ? MeasureStyled(view, text, style) : view.Fitter.Measure(text) * Layout.FontSize) + Padding * 2;
            var end = column + 1;
            while (needed > available && end < Layout.ColumnCount && covered?.ContainsKey((row, end)) != true
                && _sheet.Columns[end].GetIndex(view.Side) >= 0 && !HasStrongColor(row, end) && GetCell(view.Side, row, end).IsEmpty)
            {
                available += Layout.GetColumnLeft(end + 1) - Layout.GetColumnLeft(end);
                end++;
            }

            if (end == Layout.ColumnCount) available = Math.Max(available, needed); // 表の右端より先は何もないので、最後まで表示する

            // はみ出した範囲を同じ色で塗り、下の縦線を隠す
            var overflow = Math.Min(needed, available) - box.Width;
            if (overflow > 0) view.Surface.Fill(GetCellColor(view.Side, row, column), new Box(box.Right - 1, box.Y + 1, overflow + 1, box.Height - 2));
        }

        DrawText(view, cell, row, box, available);
    }

    private string GetText(Side side, in Cell cell, int row)
    {
        var key = (side, row, cell.Column);
        if (_texts.TryGetValue(key, out var text)) return text;
        if (_texts.Count > 50_000) _texts.Clear();
        return _texts[key] = (side == Side.Left ? _leftFormatter : _rightFormatter).Format(cell);
    }

    private void DrawText(in View view, in Cell cell, int row, Box box, double available)
    {
        var text = GetText(view.Side, cell, row);
        var size = Layout.FontSize;
        var width = (available - Padding * 2) / size;
        if (text.Length == 0 || width <= 0) return;

        var style = _book.GetWorkbook(view.Side).GetStyle(cell.Style);
        if (_showsFormats)
        {
            DrawStyledText(view, cell, text, style, box, available);
            return;
        }

        var alignment = GetAlignment(cell.Kind, style);
        if (cell.Kind == CellKind.Text && style.WrapText && (text.Contains('\n') || view.Fitter.Measure(text) > width))
        {
            var lineHeight = size * LineSpacing;
            var lines = view.Fitter.Wrap(text, width, Math.Max(1, (int)((box.Height + 2) / lineHeight)));
            var top = box.Y + Math.Max(0, (box.Height - lines.Count * lineHeight) / 2);
            foreach (var line in lines)
            {
                view.Surface.Text(line, GetTextX(view.Fitter.Measure(line)), top, lineHeight, size, Theme.Text);
                top += lineHeight;
            }

            return;
        }

        if (text.Contains('\n')) text = text.Replace('\n', ' ');
        if (view.Fitter.Measure(text) > width)
        {
            // 数値を途中で切ると別の値に見えるので、Excelと同じように # で埋める
            text = cell.Kind == CellKind.Number ? new string('#', Math.Max(1, (int)(width / view.Fitter.Measure("#")))) : view.Fitter.Truncate(text, width);
            alignment = CellAlignment.Left;
        }

        view.Surface.Text(text, GetTextX(view.Fitter.Measure(text)), box.Y, box.Height, size, Theme.Text);

        double GetTextX(double textWidth) => alignment switch
        {
            CellAlignment.Right => box.Right - Padding - textWidth * size,
            CellAlignment.Center => box.X + (box.Width - textWidth * size) / 2,
            _ => box.X + Padding,
        };
    }

    private static CellAlignment GetAlignment(CellKind kind, CellStyle style) => style.Alignment != CellAlignment.General ? style.Alignment
        : kind switch
        {
            CellKind.Number => CellAlignment.Right,
            CellKind.Boolean or CellKind.Error => CellAlignment.Center,
            _ => CellAlignment.Left,
        };

    /// <summary>現在の差分を枠で囲む。</summary>
    private void DrawCurrent(in View view, Difference difference)
    {
        if (Layout.RowCount == 0) return;
        var box = difference.IsShape ? GetShapeBox(view, difference.Shape)
            : difference.IsColumn
            ? GetCellBox(view, 0, difference.StartColumn, Layout.RowCount - 1, difference.StartColumn + difference.ColumnCount - 1)
            : GetCellBox(view, difference.StartRow, 0, difference.StartRow + difference.RowCount - 1, Layout.ColumnCount - 1);
        if (Clip(view, box) is { } visible) DrawFrame(view, visible);
    }

    private void DrawSelection(in View view, CellRange range)
    {
        if (range.Shape >= 0)
        {
            if (Clip(view, GetShapeBox(view, range.Shape)) is { } shape) DrawFrame(view, shape);
            return;
        }

        // 結合セルを選んだときは、結合した範囲全体を囲む
        if (range.IsSingle && FindMerge(view.Side, range.Top, range.Left) is { } merge) range = new CellRange(range.Side, merge.Top, merge.Left, merge.Bottom, merge.Right);
        else if (!range.IsSingle && Clip(view, GetCellBox(view, range.Top, range.Left, range.Bottom, range.Right)) is { } area) view.Surface.Fill(Theme.Selection, area);
        if (Clip(view, GetCellBox(view, range.Top, range.Left, range.Bottom, range.Right)) is { } box) DrawFrame(view, box);
    }

    /// <summary>何万行もある範囲でも、見えている範囲の少し外までで切る。まったく見えなければnull。</summary>
    private static Box? Clip(in View view, Box box)
    {
        double left = Math.Max(box.X, view.Body.X - 10), right = Math.Min(box.Right, view.Body.Right + 10);
        double top = Math.Max(box.Y, view.Body.Y - 10), bottom = Math.Min(box.Bottom, view.Body.Bottom + 10);
        return left >= right || top >= bottom ? null : new Box(left, top, right - left, bottom - top);
    }

    private static void DrawFrame(in View view, Box box) => DrawFrame(view, Theme.Current, new Box(box.X, box.Y - 1, box.Width, box.Height + 2), 2);

    /// <summary>四角形の内側に沿って枠を描く。</summary>
    private static void DrawFrame(in View view, uint color, Box box, double thickness)
    {
        view.Surface.Fill(color, box with { Height = thickness });
        view.Surface.Fill(color, new Box(box.X, box.Bottom - thickness, box.Width, thickness));
        view.Surface.Fill(color, box with { Width = thickness });
        view.Surface.Fill(color, new Box(box.Right - thickness, box.Y, thickness, box.Height));
    }

    private void DrawEmptyHeaders(IDrawSurface surface, Box pane)
    {
        surface.Fill(Theme.Header, new Box(pane.X, pane.Y, pane.Width, Layout.HeaderHeight));
        surface.Fill(Theme.Header, new Box(pane.X, pane.Y, Layout.HeaderWidth, pane.Height));
    }

    private void DrawHeaders(in View view, Box pane)
    {
        DrawEmptyHeaders(view.Surface, pane);
        var sheet = _sheet.GetSheet(view.Side);
        var size = Layout.FontSize * 0.92;

        view.Surface.PushClip(new Box(pane.X, view.Body.Y, Layout.HeaderWidth, view.Body.Height));
        for (var row = view.FirstRow; row <= view.LastRow; row++)
        {
            var box = GetCellBox(view, row, 0, row, 0);
            var index = _sheet.Rows[row].GetIndex(view.Side);
            if (index >= 0) DrawLabel(view, (index + 1).ToString(), new Box(pane.X, box.Y, Layout.HeaderWidth, box.Height), size, sheet!.GetRow(index).Hidden);
            view.Surface.Line(Theme.GridLine, pane.X, box.Bottom, view.Body.X, box.Bottom);
        }

        view.Surface.PopClip();
        view.Surface.PushClip(new Box(view.Body.X, pane.Y, view.Body.Width, Layout.HeaderHeight));
        for (var column = view.FirstColumn; column <= view.LastColumn; column++)
        {
            var box = GetCellBox(view, 0, column, 0, column);
            var index = _sheet.Columns[column].GetIndex(view.Side);
            if (index >= 0 && sheet is not null)
                DrawLabel(view, ColumnName.Get(index), new Box(box.X, pane.Y, box.Width, Layout.HeaderHeight), size, sheet.GetColumn(index)?.Hidden == true);
            view.Surface.Line(Theme.GridLine, box.Right, pane.Y, box.Right, view.Body.Y);
        }

        view.Surface.PopClip();
        view.Surface.Line(Theme.HeaderLine, pane.X, view.Body.Y, pane.Right, view.Body.Y);
        view.Surface.Line(Theme.HeaderLine, view.Body.X, pane.Y, view.Body.X, pane.Bottom);
    }

    private static void DrawLabel(in View view, string text, Box box, double size, bool isHidden)
    {
        var x = box.X + (box.Width - view.Fitter.Measure(text) * size) / 2;
        view.Surface.Text(text, x, box.Y, box.Height, size, isHidden ? Theme.HiddenText : Theme.HeaderText, isHidden);
    }
}
