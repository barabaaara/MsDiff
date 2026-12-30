using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>
/// PowerPointのファイル2つを比べる。スライド同士、図形同士、図形の中の段落同士の順に対応付ける。
/// </summary>
public sealed class PresentationComparer
{
    private readonly Document _left;
    private readonly Document _right;
    private readonly CompareOptions _options;
    private readonly CellComparer _comparer;
    private readonly CancellationToken _cancel;
    private readonly List<AlignedItem> _rows = [];
    private readonly List<Difference> _differences = [];
    private bool _isApproximate;

    private PresentationComparer(Document left, Document right, CompareOptions options, CancellationToken cancel)
    {
        (_left, _right, _options, _cancel) = (left, right, options, cancel);
        _comparer = new CellComparer(options);
    }

    public static DocumentComparison Compare(Document left, Document right, CompareOptions options, CancellationToken cancel = default) =>
        new PresentationComparer(left, right, options, cancel).Compare();

    /// <summary>図形1つ、またはノート。項目の番号は、ファイル全体の並びの中での位置。</summary>
    /// <param name="Label">図形の名前を示す見出しの番号。中身はその次から始まる。</param>
    private readonly record struct Shape(int Label, int Count, string Name, string Text, ulong Hash)
    {
        public int First => Label + 1;
    }

    private DocumentComparison Compare()
    {
        var left = _left.Slides.Select(s => new SlideContent(_left, s, _comparer)).ToArray();
        var right = _right.Slides.Select(s => new SlideContent(_right, s, _comparer)).ToArray();
        var alignment = SequenceAligner.Align([.. left.Select(s => s.Hash)], [.. right.Select(s => s.Hash)], _cancel);
        _isApproximate = alignment.IsApproximate;
        var pairs = new AlignmentBuilder(new SlideAligner(left, right, _comparer, _cancel), SlideAligner.Threshold, _cancel).Build(alignment.RightOfLeft).Rows;

        var slides = new List<SlideComparison>(pairs.Length);
        foreach (var (l, r, _) in pairs)
        {
            _cancel.ThrowIfCancellationRequested();
            var (firstRow, firstDifference) = (_rows.Count, _differences.Count);
            if (l < 0) AddOneSided(Side.Right, right[r].Slide.FirstItem, right[r].Slide.ItemCount);
            else if (r < 0) AddOneSided(Side.Left, left[l].Slide.FirstItem, left[l].Slide.ItemCount);
            else AddSlides(left[l], right[r]);

            var kind = l < 0 ? ChangeKind.Added : r < 0 ? ChangeKind.Deleted : _differences.Count > firstDifference ? ChangeKind.Modified : ChangeKind.Same;
            slides.Add(new SlideComparison(l < 0 ? null : left[l].Slide, r < 0 ? null : right[r].Slide, firstRow, _rows.Count - firstRow, kind));
        }

        return new DocumentComparison(_left, _right, [.. _rows], [.. _differences], _isApproximate,
            row => DocumentComparer.Match(_left.Items[row.Left], _right.Items[row.Right], _comparer)) { Slides = slides };
    }

    /// <summary>片側にしかないスライドや図形は、全体で1件の差分とする。</summary>
    private void AddOneSided(Side side, int first, int count)
    {
        var kind = side == Side.Left ? ChangeKind.Deleted : ChangeKind.Added;
        _differences.Add(new Difference(kind, _rows.Count, count, 0, 0));
        for (var i = first; i < first + count; i++) _rows.Add(side == Side.Left ? new AlignedItem(i, -1, kind) : new AlignedItem(-1, i, kind));
    }

    private void AddSlides(SlideContent left, SlideContent right)
    {
        AddTitles(left.Slide, right.Slide);
        foreach (var (l, r) in MatchShapes(left.Shapes, right.Shapes))
        {
            if (l is { } a && r is { } b) AddShapes(a, b);
            else if (l is { } deleted) AddOneSided(Side.Left, deleted.Label, deleted.Count + 1);
            else if (r is { } added) AddOneSided(Side.Right, added.Label, added.Count + 1);
        }
    }

    /// <summary>タイトルは、書き換えられていても組にする。</summary>
    private void AddTitles(Slide left, Slide right)
    {
        var isSame = _comparer.AreEqual(left.Title, right.Title);
        if (!isSame) _differences.Add(new Difference(ChangeKind.Modified, _rows.Count, 1, 0, 0));
        _rows.Add(new AlignedItem(left.FirstItem, right.FirstItem, isSame ? ChangeKind.Same : ChangeKind.Modified));
    }

    private void AddShapes(Shape left, Shape right)
    {
        _rows.Add(new AlignedItem(left.Label, right.Label, ChangeKind.Same)); // 図形の名前は画面に出ない情報なので、違っていても差分にしない
        var (rows, differences, isApproximate) = DocumentComparer.Align(
            GetItems(_left, left), GetItems(_right, right), _options, pairsRewritten: left.Count == right.Count, _cancel);
        _isApproximate |= isApproximate;
        _differences.AddRange(differences.Select(d => d with { StartRow = d.StartRow + _rows.Count }));
        _rows.AddRange(rows.Select(row => row with { Left = row.Left < 0 ? -1 : row.Left + left.First, Right = row.Right < 0 ? -1 : row.Right + right.First }));
    }

    private static DocItem[] GetItems(Document document, Shape shape) => [.. Enumerable.Range(shape.First, shape.Count).Select(i => document.Items[i])];

    // ---- 図形の対応 ----

    /// <summary>
    /// 図形同士を対応付け、右の順に並べる。左だけの図形は、左で1つ前にある図形の後に入れる。
    /// </summary>
    private List<(Shape? Left, Shape? Right)> MatchShapes(IReadOnlyList<Shape> left, IReadOnlyList<Shape> right)
    {
        var leftOfRight = ShapeMatcher.Match([.. left.Select(GetKey)], [.. right.Select(GetKey)], _comparer);
        var result = right.Select((shape, r) => (Left: leftOfRight[r] < 0 ? (Shape?)null : left[leftOfRight[r]], Right: (Shape?)shape)).ToList();
        for (var l = 0; l < left.Count; l++)
        {
            if (leftOfRight.Contains(l)) continue;
            var previous = l == 0 ? -1 : result.FindIndex(p => p.Left == left[l - 1]);
            result.Insert(previous + 1, (left[l], null));
        }

        return result;

        static ShapeKey GetKey(Shape shape) => new(shape.Name, shape.Text, shape.Hash);
    }

    // ---- スライドの対応 ----

    /// <summary>スライド1枚の、対応付けに使う情報。</summary>
    private sealed class SlideContent
    {
        public SlideContent(Document document, Slide slide, CellComparer comparer)
        {
            Slide = slide;
            var shapes = new List<Shape>();
            var end = slide.FirstItem + slide.ItemCount;
            for (var label = slide.FirstItem + 1; label < end;)
            {
                var next = label + 1;
                ulong hash = 0;
                for (; next < end && document.Items[next].Kind != DocItemKind.Label; next++) hash = CellComparer.Mix(hash ^ DocumentComparer.GetHash(document.Items[next], comparer));
                var text = string.Join('\n', Enumerable.Range(label + 1, next - label - 1).Select(i => document.Items[i].Text));
                shapes.Add(new Shape(label, next - label - 1, document.Items[label].Text, text, hash));
                label = next;
            }

            Shapes = shapes;
            Hash = shapes.Aggregate(comparer.GetHash(slide.Title), (h, s) => CellComparer.Mix(h ^ s.Hash));
        }

        public Slide Slide { get; }
        public IReadOnlyList<Shape> Shapes { get; }
        public ulong Hash { get; }
    }

    private sealed class SlideAligner(SlideContent[] left, SlideContent[] right, CellComparer comparer, CancellationToken cancel) : IAlignmentSource
    {
        /// <summary>この度合い以上似ているスライド同士を組にする。</summary>
        public const double Threshold = 0.4;

        private readonly string[] _leftTexts = CreateTexts(left);
        private readonly string[] _rightTexts = CreateTexts(right);

        public int LeftCount => left.Length;
        public int RightCount => right.Length;

        /// <summary>似ている度合いを調べるための文字。どのスライドにもある文字（フッターなど）は、見分ける役に立たないので除く。</summary>
        private static string[] CreateTexts(SlideContent[] slides)
        {
            const int commonCount = 4;
            var common = slides.SelectMany(s => s.Shapes.Select(shape => shape.Hash).Distinct()).GroupBy(h => h)
                .Where(g => g.Count() >= Math.Max(commonCount, slides.Length / 4)).Select(g => g.Key).ToHashSet();
            return [.. slides.Select(s => string.Join('\n', s.Shapes.Where(shape => !common.Contains(shape.Hash)).Select(shape => shape.Text).Prepend(s.Slide.Title)))];
        }

        /// <summary>タイトルが同じなら、中身が大きく変わっていても、同じスライドの変更とみなす。</summary>
        public double GetSimilarity(int l, int r)
        {
            var similarity = comparer.GetSentenceSimilarity(_leftTexts[l], _rightTexts[r]);
            var hasSameTitle = left[l].Slide.Title.Length > 0 && comparer.AreEqual(left[l].Slide.Title, right[r].Slide.Title);
            return hasSameTitle ? 0.5 + similarity / 2 : similarity;
        }

        public bool IsRewrite(int l, int r) => false;

        public int FindFirstChange(int l, int r) => -1; // 中身は、組にした後で比べる

        public int[] AlignByKey(int l0, int l1, int r0, int r1) => SequenceAligner.Align(
            [.. left[l0..l1].Select(s => comparer.GetHash(s.Slide.Title))], [.. right[r0..r1].Select(s => comparer.GetHash(s.Slide.Title))], cancel).RightOfLeft;

        public bool IsIgnorable(Side side, int index) => false;
    }
}
