using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>表のうち、書式を比べるときに描く部分。文字の色と大きさ、塗りつぶし、罫線を、ファイルの設定に近い見た目で出す。</summary>
public sealed partial class GridPainter
{
    /// <summary>Excelの標準の大きさ。この大きさの文字を、書式を比べないときと同じ大きさで描く。</summary>
    private const double StandardFontSize = 11;

    /// <summary>字下げ1段の幅。</summary>
    private const double IndentWidth = 9;

    private const int VerticalText = 255;

    private TextFitter? _boldFitter;

    private CellStyle GetStyle(Side side, int row, int column)
    {
        var sheetRow = _sheet.Rows[row].GetIndex(side);
        var sheetColumn = _sheet.Columns[column].GetIndex(side);
        return sheetRow < 0 || sheetColumn < 0 || _sheet.GetSheet(side) is not { } sheet ? CellStyle.Default : _book.GetWorkbook(side).GetStyle(sheet.GetStyle(sheetRow, sheetColumn));
    }

    // ---- 塗りつぶし ----

    /// <summary>セルの塗りつぶしを描く。違いのあるセルでは、違いの色を残す。</summary>
    private void DrawFills(in View view)
    {
        for (var row = view.FirstRow; row <= view.LastRow; row++)
        {
            if (_sheet.Rows[row].Kind is ChangeKind.Added or ChangeKind.Deleted) continue;
            for (var column = view.FirstColumn; column <= view.LastColumn;)
            {
                // 同じ色が続くセルは、まとめて塗る
                var color = GetFill(view.Side, row, column);
                var end = column + 1;
                while (end <= view.LastColumn && GetFill(view.Side, row, end) == color) end++;
                if (color != 0) view.Surface.Fill(color, GetCellBox(view, row, column, row, end - 1));
                column = end;
            }
        }
    }

    private uint GetFill(Side side, int row, int column) =>
        _sheet.Columns[column].Kind == ChangeKind.Same && !HasStrongColor(row, column) ? GetStyle(side, row, column).Fill.Color : 0;

    // ---- 罫線 ----

    /// <summary>セルの間の罫線を描く。同じ線が続くところは、まとめて1本にする。</summary>
    private void DrawBorders(in View view, Dictionary<(int Row, int Column), MergeBox>? covered)
    {
        var (firstRow, lastRow) = (view.FirstRow, Math.Min(view.LastRow + 1, Layout.RowCount - 1));
        var (firstColumn, lastColumn) = (view.FirstColumn, Math.Min(view.LastColumn + 1, Layout.ColumnCount - 1));
        var borders = new CellBorders[lastRow - firstRow + 1, lastColumn - firstColumn + 1];
        for (var row = firstRow; row <= lastRow; row++)
        {
            for (var column = firstColumn; column <= lastColumn; column++) borders[row - firstRow, column - firstColumn] = GetStyle(view.Side, row, column).Borders;
        }

        CellBorders Get(int row, int column) => row < firstRow || row > lastRow || column < firstColumn || column > lastColumn ? CellBorders.None : borders[row - firstRow, column - firstColumn];

        // 横の線。最初の行の上の線から、最後の行の下の線まで
        for (var row = firstRow - 1; row <= view.LastRow; row++)
        {
            for (var column = firstColumn; column <= view.LastColumn;)
            {
                var line = GetHorizontal(row, column);
                var end = column + 1;
                while (end <= view.LastColumn && GetHorizontal(row, end) == line) end++;
                if (line.Style != LineStyle.None)
                {
                    var y = view.OriginY + Layout.GetRowTop(row + 1);
                    DrawBorder(view.Surface, line, view.OriginX + Layout.GetColumnLeft(column), y, view.OriginX + Layout.GetColumnLeft(end), y);
                }

                column = end;
            }
        }

        // 縦の線
        for (var column = firstColumn - 1; column <= view.LastColumn; column++)
        {
            for (var row = firstRow; row <= view.LastRow;)
            {
                var line = GetVertical(row, column);
                var end = row + 1;
                while (end <= view.LastRow && GetVertical(end, column) == line) end++;
                if (line.Style != LineStyle.None)
                {
                    var x = view.OriginX + Layout.GetColumnLeft(column + 1);
                    DrawBorder(view.Surface, line, x, view.OriginY + Layout.GetRowTop(row), x, view.OriginY + Layout.GetRowTop(end));
                }

                row = end;
            }
        }

        DrawDiagonals(view, borders, covered);

        BorderLine GetHorizontal(int row, int column) => AreMerged(row, column, row + 1, column) ? default : BorderLine.Choose(Get(row, column).Bottom, Get(row + 1, column).Top);

        BorderLine GetVertical(int row, int column) => AreMerged(row, column, row, column + 1) ? default : BorderLine.Choose(Get(row, column).Right, Get(row, column + 1).Left);

        // 結合セルの内側の線は見えない
        bool AreMerged(int row, int column, int otherRow, int otherColumn) => covered is not null
            && covered.TryGetValue((row, column), out var merge) && covered.TryGetValue((otherRow, otherColumn), out var other) && merge == other;
    }

    private void DrawDiagonals(in View view, CellBorders[,] borders, Dictionary<(int Row, int Column), MergeBox>? covered)
    {
        for (var row = view.FirstRow; row <= view.LastRow; row++)
        {
            for (var column = view.FirstColumn; column <= view.LastColumn; column++)
            {
                var (falling, rising) = (borders[row - view.FirstRow, column - view.FirstColumn].Falling, borders[row - view.FirstRow, column - view.FirstColumn].Rising);
                if (falling.Style == LineStyle.None && rising.Style == LineStyle.None) continue;
                var box = GetCellBox(view, row, column, row, column);
                if (covered?.TryGetValue((row, column), out var merge) == true)
                {
                    if ((merge.Top, merge.Left) != (row, column)) continue;
                    box = GetCellBox(view, merge.Top, merge.Left, merge.Bottom, merge.Right);
                }

                if (falling.Style != LineStyle.None) view.Surface.Slash(falling.Color, box.X, box.Y, box.Right, box.Bottom, GetThickness(falling.Style));
                if (rising.Style != LineStyle.None) view.Surface.Slash(rising.Color, box.X, box.Bottom, box.Right, box.Y, GetThickness(rising.Style));
            }
        }
    }

    private static double GetThickness(LineStyle style) => style switch
    {
        LineStyle.Thick => 3,
        LineStyle.Medium or LineStyle.MediumDashed or LineStyle.MediumDashDot or LineStyle.MediumDashDotDot or LineStyle.SlantDashDot => 2,
        _ => 1,
    };

    /// <summary>罫線1本を、セルの境目に合わせて描く。</summary>
    private static void DrawBorder(IDrawSurface surface, BorderLine line, double x1, double y1, double x2, double y2)
    {
        if (line.Style == LineStyle.Double)
        {
            Draw(-2, 1);
            Draw(0, 1);
            return;
        }

        var thickness = GetThickness(line.Style);
        var (dash, gap) = line.Style switch
        {
            LineStyle.Hair or LineStyle.Dotted => (2, 2),
            LineStyle.Thin or LineStyle.Medium or LineStyle.Thick => (0, 0),
            _ => (6, 3), // 破線と一点鎖線。細かい違いは詳細欄の文字で示す
        };
        var offset = thickness == 1 ? -1 : -2;
        if (dash == 0) Draw(offset, thickness);
        else
        {
            var length = x1 == x2 ? y2 - y1 : x2 - x1;
            for (double position = 0; position < length; position += dash + gap) DrawPart(offset, thickness, position, Math.Min(dash, length - position));
        }

        // 縦と横の線が角で途切れないように、線の太さの分だけ手前から描く
        void Draw(double offset, double thickness) => DrawPart(offset, thickness, offset, (x1 == x2 ? y2 - y1 : x2 - x1) - offset);

        void DrawPart(double offset, double thickness, double start, double length) => surface.Fill(line.Color, x1 == x2
            ? new Box(x1 + offset, y1 + start, thickness, length) : new Box(x1 + start, y1 + offset, length, thickness));
    }

    // ---- 書式だけの違い ----

    /// <summary>書式だけが違うセルを、内側の枠で示す。塗りつぶすと、違いのある色そのものが見えなくなるためである。</summary>
    private void DrawFormatMarks(in View view, Dictionary<(int Row, int Column), MergeBox>? covered)
    {
        const double inset = 1, thickness = 2;
        HashSet<MergeBox>? marked = null;
        for (var row = view.FirstRow; row <= view.LastRow; row++)
        {
            foreach (var (column, kinds) in GetChanges(row))
            {
                if (kinds != CellChanges.Format || column < view.FirstColumn || column > view.LastColumn) continue;
                var box = GetCellBox(view, row, column, row, column);
                if (covered?.TryGetValue((row, column), out var merge) == true)
                {
                    if (!(marked ??= []).Add(merge)) continue;
                    box = GetCellBox(view, merge.Top, merge.Left, merge.Bottom, merge.Right);
                }

                DrawFrame(view, Theme.Difference.Strong, new Box(box.X + inset, box.Y + inset, Math.Max(1, box.Width - inset * 2 - 1), Math.Max(1, box.Height - inset * 2 - 1)), thickness);
            }
        }
    }

    // ---- 文字 ----

    private double GetFontSize(CellFont font) => Layout.FontSize * font.Size / StandardFontSize;

    private TextFitter GetFitter(in View view, CellFont font)
    {
        if (!font.Bold) return view.Fitter;
        var surface = view.Surface;
        return _boldFitter ??= new TextFitter(c => surface.GetAdvance(c, bold: true));
    }

    /// <summary>書式の違う部分に分けた、文字の並び。</summary>
    private TextRun[] GetRuns(Side side, string text, CellFont font) =>
        _book.GetWorkbook(side).TextRuns.TryGetValue(text, out var runs) ? runs : [new TextRun(0, text.Length, font)];

    /// <summary>1行に並べたときの、字下げも含めた幅。</summary>
    private double MeasureStyled(in View view, string text, CellStyle style)
    {
        var width = style.Indent * IndentWidth * Layout.Zoom;
        foreach (var run in GetRuns(view.Side, text, style.Font)) width += MeasureRun(view, text.Substring(run.Start, run.Length), run.Font ?? style.Font);
        return width;
    }

    private double MeasureRun(in View view, string text, CellFont font) => GetFitter(view, font).Measure(text) * GetFontSize(font);

    private void DrawStyledText(in View view, in Cell cell, string text, CellStyle style, Box box, double available)
    {
        var size = GetFontSize(style.Font);
        var fitter = GetFitter(view, style.Font);
        var indent = style.Indent * IndentWidth * Layout.Zoom;
        var width = available - Padding * 2 - indent;
        if (width <= 0) return;

        var alignment = GetAlignment(cell.Kind, style);
        var isStacked = style.Rotation == VerticalText;
        if (isStacked) alignment = CellAlignment.Center;
        List<string> lines;
        var isTooWide = false;
        if (isStacked) lines = fitter.Wrap(text, 0, 200); // 1文字ずつ縦に並べる
        else if (cell.Kind == CellKind.Text && style.WrapText) lines = fitter.Wrap(text, width / size, 200);
        else
        {
            isTooWide = (cell.Kind == CellKind.Text ? MeasureStyled(view, text, style) - indent : fitter.Measure(text) * size) > width;
            if (text.Contains('\n')) text = text.Replace('\n', ' ');
            if (isTooWide)
            {
                // 数値を途中で切ると別の値に見えるので、Excelと同じように # で埋める
                if (cell.Kind == CellKind.Number) text = new string('#', Math.Max(1, (int)(width / size / fitter.Measure("#"))));
                alignment = CellAlignment.Left;
            }

            lines = [text];
        }

        var lineHeight = size * LineSpacing;
        var total = lines.Count * lineHeight;
        var top = total > box.Height ? box.Y : style.VerticalPosition switch // 入りきらないときは、先頭の行から見せる
        {
            VerticalPosition.Top => box.Y + 1,
            VerticalPosition.Center => box.Y + (box.Height - total) / 2,
            _ => box.Bottom - total - 1,
        };
        if (lines.Count == 1 && total > box.Height) top = box.Y + (box.Height - total) / 2;

        var needsClip = isTooWide || (lines.Count > 1 && total > box.Height);
        if (needsClip) view.Surface.PushClip(box with { Width = Math.Max(box.Width, available) });
        var runs = cell.Kind == CellKind.Text ? GetRuns(view.Side, cell.Text, style.Font) : [new TextRun(0, int.MaxValue, style.Font)];
        var start = 0;
        foreach (var line in lines)
        {
            if (top > box.Bottom) break;
            DrawStyledLine(view, line, start, runs, style.Font, x: alignment switch
            {
                CellAlignment.Right => box.Right - Padding - indent - MeasureLine(view, line, start, runs, style.Font),
                CellAlignment.Center => box.X + (box.Width - MeasureLine(view, line, start, runs, style.Font)) / 2,
                _ => box.X + Padding + indent,
            }, top, lineHeight);
            top += lineHeight;
            start += line.Length;
            if (start < cell.Text.Length && cell.Text[start] == '\n') start++; // 折り返しで分かれた行には、改行の文字が含まれない
        }

        if (needsClip) view.Surface.PopClip();
    }

    private double MeasureLine(in View view, string line, int start, TextRun[] runs, CellFont font)
    {
        double width = 0;
        foreach (var (from, length, part) in Split(line, start, runs)) width += MeasureRun(view, line.Substring(from, length), part ?? font);
        return width;
    }

    /// <summary>1行の文字を、書式ごとに分ける。位置は、行の先頭からの文字数。</summary>
    /// <param name="start">行の先頭が、セルの文字の何文字目か。</param>
    private static IEnumerable<(int Start, int Length, CellFont? Font)> Split(string line, int start, TextRun[] runs)
    {
        foreach (var run in runs)
        {
            var from = Math.Max(run.Start, start);
            var to = Math.Min(run.Length == int.MaxValue ? int.MaxValue : run.Start + run.Length, start + line.Length);
            if (from < to) yield return (from - start, to - from, run.Font);
        }
    }

    private void DrawStyledLine(in View view, string line, int start, TextRun[] runs, CellFont font, double x, double top, double height)
    {
        foreach (var (from, length, part) in Split(line, start, runs))
        {
            var current = part ?? font;
            var text = line.Substring(from, length);
            var (size, width) = (GetFontSize(current), MeasureRun(view, text, current));
            view.Surface.Text(text, x, top, height, size, current.Color, current.Italic, current.Bold);
            var middle = top + height / 2;
            if (current.Strike) view.Surface.Line(current.Color, x, middle + 1, x + width, middle + 1);
            if (current.Underline) view.Surface.Line(current.Color, x, middle + size / 2 + 1, x + width, middle + size / 2 + 1);
            x += width;
        }
    }
}
