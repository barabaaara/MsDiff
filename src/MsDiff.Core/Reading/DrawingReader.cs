using System.Globalization;
using System.Text;
using System.Xml;
using MsDiff.Core.Model;

namespace MsDiff.Core.Reading;

/// <summary>シートに置かれた図形（<c>xl/drawings/drawing*.xml</c>）から、文字のあるものを読む。</summary>
internal sealed class DrawingReader
{
    private const double PixelsPerEmu = 1 / 9525.0;

    private readonly XmlReader _reader;
    private readonly SheetRuler _rows;
    private readonly SheetRuler _columns;
    private readonly List<SheetShape> _shapes = [];

    private DrawingReader(XmlReader reader, Sheet sheet, int digitWidth)
    {
        _reader = reader;
        _rows = new SheetRuler(row => sheet.GetRow(row) is var r && r.Hidden ? 0 : (r.Height ?? sheet.DefaultRowHeight) * 96 / 72);
        _columns = new SheetRuler(column => sheet.GetColumn(column)?.Hidden == true ? 0 : sheet.GetColumnWidth(column, digitWidth) * digitWidth);
    }

    /// <returns>文字のある図形と、画像やグラフなど、比べていないものがあるか。</returns>
    public static (IReadOnlyList<SheetShape> Shapes, bool HasPictures) Read(OfficePackage package, string part, Sheet sheet, int digitWidth)
    {
        using var reader = package.OpenPart(part);
        if (reader is null || reader.MoveToContent() != XmlNodeType.Element) return ([], false);
        var drawing = new DrawingReader(reader, sheet, digitWidth);
        var hasPictures = false;
        foreach (var name in reader.ReadElements())
        {
            if (name is "twoCellAnchor" or "oneCellAnchor" or "absoluteAnchor") hasPictures |= drawing.ReadAnchor();
        }

        return (drawing._shapes, hasPictures);
    }

    /// <summary>四角形の範囲。単位は、その場所の座標による。</summary>
    private readonly record struct Area(double X, double Y, double Width, double Height)
    {
        /// <summary>グループの中の座標で表した範囲を、グループの外の座標に直す。</summary>
        public Area Place(Area child, Area inner) => inner.Width <= 0 || inner.Height <= 0 ? this : new Area(
            X + (child.X - inner.X) / inner.Width * Width, Y + (child.Y - inner.Y) / inner.Height * Height,
            child.Width / inner.Width * Width, child.Height / inner.Height * Height);
    }

    // ---- 位置 ----

    /// <summary>図形1つと、その位置を読む。戻り値は、画像やグラフがあったか。</summary>
    private bool ReadAnchor()
    {
        (double X, double Y)? from = null, to = null;
        double x = 0, y = 0, width = 0, height = 0;
        var hasPictures = false;
        foreach (var name in _reader.ReadElements())
        {
            switch (name)
            {
                case "from":
                    from = ReadMarker();
                    break;
                case "to":
                    to = ReadMarker();
                    break;
                case "pos":
                    (x, y) = (ParseLength("x"), ParseLength("y"));
                    break;
                case "ext" when _reader.GetAttribute("cx") is not null:
                    (width, height) = (ParseLength("cx"), ParseLength("cy"));
                    break;
                case "Fallback" or "clientData":
                    _reader.SkipContent();
                    break;
                case "sp" or "grpSp" or "pic" or "graphicFrame" or "cxnSp":
                    if (from is { } start) (x, y) = start;
                    if (to is { } end) (width, height) = (end.X - x, end.Y - y);
                    hasPictures |= ReadObject(name, new Area(x, y, width, height), null);
                    break;
            }
        }

        return hasPictures;
    }

    private (double X, double Y) ReadMarker()
    {
        int column = 0, row = 0;
        double x = 0, y = 0;
        foreach (var name in _reader.ReadElements())
        {
            var value = ReadText();
            switch (name)
            {
                case "col":
                    column = (int)ParseNumber(value);
                    break;
                case "row":
                    row = (int)ParseNumber(value);
                    break;
                case "colOff":
                    x = ParseNumber(value) * PixelsPerEmu;
                    break;
                case "rowOff":
                    y = ParseNumber(value) * PixelsPerEmu;
                    break;
            }
        }

        // セルの幅より大きいずれは、Excelと同じくセルの端で止める
        return (_columns.GetPosition(column, x), _rows.GetPosition(row, y));
    }

    private string ReadText()
    {
        var text = new StringBuilder();
        _reader.ReadTextTo(text);
        return text.ToString();
    }

    private static double ParseNumber(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private double ParseLength(string attribute) => ParseNumber(_reader.GetAttribute(attribute)) * PixelsPerEmu;

    // ---- 図形 ----

    /// <param name="inner">グループの中の図形のとき、グループの中の座標の範囲。</param>
    private bool ReadObject(string kind, Area area, Area? inner)
    {
        switch (kind)
        {
            case "sp":
                ReadShape(area, inner);
                return false;
            case "grpSp":
                return ReadGroup(area, inner);
            case "cxnSp": // 線
                _reader.SkipContent();
                return false;
            default:
                _reader.SkipContent();
                return true;
        }
    }

    private bool ReadGroup(Area area, Area? inner)
    {
        Area? children = null;
        var hasPictures = false;
        foreach (var name in _reader.ReadElements())
        {
            switch (name)
            {
                case "grpSpPr":
                    foreach (var property in _reader.ReadElements())
                    {
                        if (property != "xfrm") continue;
                        var (own, child) = ReadTransform();
                        if (inner is { } parent) area = area.Place(own, parent);
                        children = child;
                    }

                    break;
                case "Fallback" or "extLst":
                    _reader.SkipContent();
                    break;
                case "sp" or "grpSp" or "pic" or "graphicFrame" or "cxnSp":
                    hasPictures |= ReadObject(name, area, children);
                    break;
            }
        }

        return hasPictures;
    }

    /// <summary>図形の位置と、グループの中の座標の範囲を読む。</summary>
    private (Area Own, Area Children) ReadTransform()
    {
        Area own = default, children = default;
        foreach (var name in _reader.ReadElements())
        {
            switch (name)
            {
                case "off":
                    own = own with { X = ParseLength("x"), Y = ParseLength("y") };
                    break;
                case "ext":
                    own = own with { Width = ParseLength("cx"), Height = ParseLength("cy") };
                    break;
                case "chOff":
                    children = children with { X = ParseLength("x"), Y = ParseLength("y") };
                    break;
                case "chExt":
                    children = children with { Width = ParseLength("cx"), Height = ParseLength("cy") };
                    break;
            }
        }

        return (own, children);
    }

    private void ReadShape(Area area, Area? inner)
    {
        string? shapeName = null;
        var isHidden = false;
        bool? isFilled = null;
        var hasStyleFill = false;
        var shape = new SheetShape("", "", default, default);
        foreach (var name in _reader.ReadElements())
        {
            switch (name)
            {
                case "cNvPr":
                    shapeName ??= _reader.GetAttribute("name");
                    isHidden = _reader.GetAttribute("hidden") is "1" or "true";
                    break;
                case "spPr":
                    foreach (var property in _reader.ReadElements())
                    {
                        if (property == "xfrm" && ReadTransform() is var (own, _) && inner is { } parent) area = area.Place(own, parent);
                        else if (property == "noFill") isFilled ??= false;
                        else if (property is "solidFill" or "gradFill" or "pattFill" or "blipFill") isFilled ??= true;
                        else if (property is "ln" or "custGeom" or "effectLst" or "extLst") _reader.SkipContent(); // 線の色などを、塗りつぶしと取り違えない
                    }

                    break;
                case "fillRef":
                    hasStyleFill = _reader.GetAttribute("idx") is not (null or "0");
                    break;
                case "txBody":
                    shape = ReadBody(shape);
                    break;
                case "Fallback" or "extLst":
                    _reader.SkipContent();
                    break;
            }
        }

        if (isHidden || string.IsNullOrWhiteSpace(shape.Text)) return;
        _shapes.Add(shape with
        {
            Name = shapeName ?? "",
            IsFilled = isFilled ?? hasStyleFill,
            TopLeft = FindPoint(area.X, area.Y),
            BottomRight = FindPoint(area.X + area.Width, area.Y + area.Height),
        });
    }

    private SheetPoint FindPoint(double x, double y)
    {
        var (column, offsetX) = _columns.Find(x);
        var (row, offsetY) = _rows.Find(y);
        return new SheetPoint(row, column, offsetX, offsetY);
    }

    // ---- 文字 ----

    /// <summary>図形の中の文字を読む。大きさと横の位置は、最初の段落のものを使う。</summary>
    private SheetShape ReadBody(SheetShape shape)
    {
        var text = new StringBuilder();
        var paragraphCount = 0;
        double? size = null;
        foreach (var name in _reader.ReadElements())
        {
            switch (name)
            {
                case "bodyPr":
                    shape = shape with
                    {
                        VerticalPosition = _reader.GetAttribute("anchor") switch
                        {
                            "ctr" or "just" or "dist" => VerticalPosition.Center,
                            "b" => VerticalPosition.Bottom,
                            _ => VerticalPosition.Top,
                        },
                        Alignment = _reader.GetAttribute("anchorCtr") is "1" or "true" ? CellAlignment.Center : CellAlignment.Left,
                    };
                    break;
                case "p":
                    if (paragraphCount++ > 0) text.Append('\n');
                    break;
                case "pPr" when paragraphCount == 1:
                    shape = shape with
                    {
                        Alignment = _reader.GetAttribute("algn") switch
                        {
                            "ctr" => CellAlignment.Center,
                            "r" => CellAlignment.Right,
                            _ => shape.Alignment,
                        },
                    };
                    break;
                case "rPr" when size is null && ParseNumber(_reader.GetAttribute("sz")) is > 0 and var value:
                    size = value / 100;
                    break;
                case "br":
                    text.Append('\n');
                    _reader.SkipContent();
                    break;
                case "t":
                    _reader.ReadTextTo(text);
                    break;
                case "Fallback" or "extLst":
                    _reader.SkipContent();
                    break;
            }
        }

        return shape with { Text = text.Replace("\r\n", "\n").Replace("_x000B_", "\n").ToString(), FontSize = size ?? shape.FontSize };
    }

    /// <summary>行または列の位置を、必要なところまで順に計算する。</summary>
    private sealed class SheetRuler(Func<int, double> getSize)
    {
        private const int MaxCount = 1_048_576;

        private readonly List<double> _starts = [0];

        private double GetStart(int index)
        {
            for (var i = _starts.Count - 1; i < Math.Min(index, MaxCount); i++) _starts.Add(_starts[i] + getSize(i));
            return _starts[Math.Clamp(index, 0, MaxCount)];
        }

        public double GetPosition(int index, double offset) => Math.Min(GetStart(index) + Math.Max(0, offset), Math.Max(GetStart(index), GetStart(index + 1)));

        /// <summary>位置のある行（列）と、その始まりからの距離。</summary>
        public (int Index, double Offset) Find(double position)
        {
            position = Math.Max(0, position);
            for (var step = 64; _starts[^1] <= position && _starts.Count <= MaxCount; step *= 2) GetStart(_starts.Count + step);
            var index = _starts.BinarySearch(position);
            index = Math.Max(0, index < 0 ? ~index - 1 : index);
            return (index, position - _starts[index]);
        }
    }
}
