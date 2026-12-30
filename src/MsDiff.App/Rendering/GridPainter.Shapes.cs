using MsDiff.Core.Diff;
using MsDiff.Core.Model;

namespace MsDiff.App.Rendering;

/// <summary>表のうち、シートに置かれた図形とテキストボックスを描く部分。形は四角形で代表し、文字が読めることを優先する。</summary>
public sealed partial class GridPainter
{
    private const double ShapePadding = 5;

    private readonly Dictionary<(Side Side, int Index), ShapeText> _shapeTexts = [];

    /// <summary>図形の中に収めた文字。</summary>
    /// <param name="Lines">行ごとの文字と、図形の文字の何文字目から始まるか、行の幅。</param>
    /// <param name="Top">図形の上端から、最初の行の上端までの距離。</param>
    private sealed record ShapeText(IReadOnlyList<(string Text, int Start, double Width)> Lines, double Top, double FontSize, IReadOnlyList<TextRange> Changes)
    {
        public double LineHeight => FontSize * LineSpacing;
    }

    private Box GetShapeBox(in View view, int index)
    {
        var box = Layout.GetShapeBox(view.Side, index);
        return box with { X = box.X + view.OriginX, Y = box.Y + view.OriginY };
    }

    private void DrawShapes(in View view)
    {
        foreach (var (index, position) in Layout.GetShapes(view.Side))
        {
            var box = position with { X = position.X + view.OriginX, Y = position.Y + view.OriginY };
            if (box.Right <= view.Body.X || box.X >= view.Body.Right || box.Bottom <= view.Body.Y || box.Y >= view.Body.Bottom) continue;
            DrawShape(view, _sheet.Shapes[index], index, box);
        }
    }

    private void DrawShape(in View view, ShapeComparison comparison, int index, Box box)
    {
        var shape = comparison.GetShape(view.Side)!;
        var text = GetShapeText(view.Side, index, view.Fitter);
        var isChanged = comparison.Kind != ChangeKind.Same;

        // 塗りつぶしのない図形は、下のセルを囲むために使われることが多いので、文字の行だけに色を付ける
        if (shape.IsFilled) view.Surface.Fill(isChanged ? Theme.Difference.Pale : Theme.Background, box);
        DrawFrame(view, isChanged ? Theme.Difference.MarkOutline : Theme.ShapeLine, box, 1);

        view.Surface.PushClip(box);
        var top = box.Y + text.Top;
        foreach (var (line, start, width) in text.Lines)
        {
            if (top > box.Bottom) break;
            var x = GetLineLeft(shape, box, width);
            if (isChanged && !shape.IsFilled) view.Surface.Fill(Theme.Difference.Pale, new Box(x - 2, top, width + 4, text.LineHeight));
            foreach (var change in text.Changes)
            {
                var (from, to) = (Math.Max(change.Start, start) - start, Math.Min(change.End, start + line.Length) - start);
                if (from >= to) continue;
                var left = view.Fitter.Measure(line[..from]) * text.FontSize;
                view.Surface.Fill(Theme.Difference.Strong, new Box(x + left, top, view.Fitter.Measure(line[from..to]) * text.FontSize, text.LineHeight));
            }

            view.Surface.Text(line, x, top, text.LineHeight, text.FontSize, Theme.Text);
            top += text.LineHeight;
        }

        view.Surface.PopClip();
    }

    private static double GetLineLeft(SheetShape shape, Box box, double width) => shape.Alignment switch
    {
        CellAlignment.Center => Math.Max(box.X + ShapePadding, box.X + (box.Width - width) / 2),
        CellAlignment.Right => Math.Max(box.X + ShapePadding, box.Right - ShapePadding - width),
        _ => box.X + ShapePadding,
    };

    /// <summary>図形の文字を、図形の幅で折り返す。スクロールのたびに使うので、結果を覚えておく。</summary>
    private ShapeText GetShapeText(Side side, int index, TextFitter fitter)
    {
        if (_shapeTexts.TryGetValue((side, index), out var cached)) return cached;
        var comparison = _sheet.Shapes[index];
        var shape = comparison.GetShape(side)!;
        var box = Layout.GetShapeBox(side, index);
        var size = Layout.FontSize * shape.FontSize / StandardFontSize;
        var lines = new List<(string, int, double)>();
        var start = 0;
        foreach (var line in fitter.Wrap(shape.Text, Math.Max(1, (box.Width - ShapePadding * 2) / size), int.MaxValue))
        {
            lines.Add((line, start, fitter.Measure(line) * size));
            start += line.Length;
            if (start < shape.Text.Length && shape.Text[start] == '\n') start++;
        }

        var space = box.Height - lines.Count * size * LineSpacing;
        var top = space <= 0 ? 0 : shape.VerticalPosition switch
        {
            VerticalPosition.Center => space / 2,
            VerticalPosition.Bottom => Math.Max(0, space - ShapePadding),
            _ => Math.Min(space, ShapePadding),
        };
        IReadOnlyList<TextRange> changes = [];
        if (comparison is { Kind: ChangeKind.Modified, Left: { } left, Right: { } right })
        {
            var difference = new TextDiffer(_options).Compare(left.Text, right.Text);
            changes = side == Side.Left ? difference.Left : difference.Right;
        }

        return _shapeTexts[(side, index)] = new ShapeText(lines, top, size, changes);
    }

    /// <summary>位置にある図形の番号。重なっていれば、上にあるもの。なければ-1。</summary>
    /// <param name="x">表の左端からの距離。</param>
    /// <param name="y">表の上端からの距離。</param>
    public int FindShape(Side side, double x, double y, TextFitter fitter)
    {
        foreach (var (index, box) in Layout.GetShapes(side).Reverse())
        {
            if (!box.Contains(x, y)) continue;
            var shape = _sheet.Shapes[index].GetShape(side)!;
            if (shape.IsFilled) return index;

            // 塗りつぶしのない図形では、文字のある場所だけを図形とみなす。下のセルを選べるようにするためである
            var text = GetShapeText(side, index, fitter);
            var line = (int)Math.Floor((y - box.Y - text.Top) / text.LineHeight);
            if (line < 0 || line >= text.Lines.Count) continue;
            var left = GetLineLeft(shape, box, text.Lines[line].Width);
            if (x >= left && x <= left + text.Lines[line].Width) return index;
        }

        return -1;
    }
}
