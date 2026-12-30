using MsDiff.Core.Model;

namespace MsDiff.Core.Diff;

/// <summary>利用者が指定した、シートの組み合わせ。</summary>
public readonly record struct SheetPair(string Left, string Right);

/// <summary>Excelファイル2つを、同じ名前のシート同士で比べる。</summary>
public static class WorkbookComparer
{
    /// <param name="manualPairs">名前の違うシートを組にする指定。同じ名前より優先する。見つからない名前は無視する。</param>
    public static WorkbookComparison Compare(Workbook left, Workbook right, CompareOptions options,
        IReadOnlyCollection<SheetPair>? manualPairs = null, CancellationToken cancel = default)
    {
        var pairs = PairSheets(left.Sheets, right.Sheets, manualPairs ?? []);
        var alignments = new SheetAlignment?[pairs.Count];
        var results = new SheetComparison[pairs.Count];
        var parallel = new ParallelOptions { CancellationToken = cancel };
        var hasDetails = left.HasDetails && right.HasDetails; // 旧形式のファイルでは、値だけを比べる
        var formats = hasDetails && options.ComparesFormats ? new FormatComparer(left, right) : null;
        try
        {
            Parallel.For(0, pairs.Count, parallel, i =>
            {
                if (pairs[i] is ({ } l, { } r)) alignments[i] = new SheetComparer(options, cancel).Align(l, r);
            });

            // 数式の比較では、ほかのシートの行と列の対応も使うので、全部のシートを揃えてから始める
            var formulas = hasDetails && options.ComparesFormulas ? new FormulaComparer(alignments.OfType<SheetAlignment>()) : null;
            var builder = new SheetResultBuilder(options, formulas, formats, hasDetails && options.ComparesShapes, cancel);
            Parallel.For(0, pairs.Count, parallel, i =>
            {
                var (l, r) = pairs[i];
                results[i] = alignments[i] is { } alignment ? builder.Build(GetName(l, r), alignment) : builder.CreateOneSided(GetName(l, r), l, r);
            });
        }
        catch (AggregateException ex) when (cancel.IsCancellationRequested)
        {
            throw new OperationCanceledException("比較を中止した", ex, cancel);
        }

        return new WorkbookComparison(left, right, results) { ComparesFormats = formats is not null };
    }

    private static string GetName(Sheet? left, Sheet? right) =>
        left is null || right is null || string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase)
            ? (right ?? left)!.Name
            : $"{left.Name} ⇔ {right.Name}";

    /// <summary>右のファイルの順番に並べ、左だけにあるシートは元の位置に近いところへ入れる。</summary>
    private static List<(Sheet? Left, Sheet? Right)> PairSheets(IReadOnlyList<Sheet> left, IReadOnlyList<Sheet> right, IReadOnlyCollection<SheetPair> manualPairs)
    {
        // Excelのシート名は、大文字と小文字を区別しない
        var comparer = StringComparer.OrdinalIgnoreCase;
        var leftByName = left.ToDictionary(s => s.Name, comparer);
        var rightNames = right.Select(s => s.Name).ToHashSet(comparer);
        var partners = new Dictionary<string, Sheet>(comparer); // 右のシート名から、左の相手を引く
        var used = new HashSet<string>(comparer);
        foreach (var pair in manualPairs)
        {
            if (!rightNames.Contains(pair.Right) || !leftByName.TryGetValue(pair.Left, out var sheet) || used.Contains(pair.Left)) continue;
            if (partners.TryAdd(pair.Right, sheet)) used.Add(pair.Left);
        }

        foreach (var name in right.Select(s => s.Name))
        {
            if (!partners.ContainsKey(name) && leftByName.TryGetValue(name, out var sheet) && used.Add(name)) partners[name] = sheet;
        }

        var pairs = right.Select(r => (Left: partners.GetValueOrDefault(r.Name), Right: (Sheet?)r)).ToList();
        for (var i = 0; i < left.Count; i++)
        {
            if (used.Contains(left[i].Name)) continue;
            var previous = i == 0 ? -1 : pairs.FindIndex(p => p.Left == left[i - 1]);
            pairs.Insert(previous + 1, (left[i], null));
        }

        return pairs;
    }
}
