using MsDiff.Core.Model;

namespace MsDiff.App.Services;

/// <summary>比べられなかった内容を、利用者向けの文にする。</summary>
public static class NoteMessages
{
    public static IReadOnlyList<string> Create(FileComparison result)
    {
        var notes = result.LeftNotes.Select(n => (Side: "左", Note: n)).Concat(result.RightNotes.Select(n => (Side: "右", Note: n))).ToArray();
        return [.. new[]
            {
                NoteKind.LegacyFormat, NoteKind.UnreadableSheet, NoteKind.UnreadablePart, NoteKind.UnsupportedSheet,
                NoteKind.Drawing, NoteKind.Comment, NoteKind.Picture, NoteKind.FormulaWithoutValue, NoteKind.FarFormat,
            }
            .Select(kind => (Kind: kind, Sheets: kind switch
            {
                NoteKind.Picture => DescribeCounts(notes),
                NoteKind.LegacyFormat => string.Join("と", notes.Where(n => n.Note.Kind == kind).Select(n => n.Side)),
                _ => Describe(notes.Where(n => n.Note.Kind == kind)),
            }))
            .Where(g => g.Sheets.Length > 0)
            .Select(g => $"{GetText(g.Kind)}：{g.Sheets}")];
    }

    /// <summary>シートの名前を並べる。左右の両方にあるものは1つにまとめる。</summary>
    private static string Describe(IEnumerable<(string Side, ReadNote Note)> notes) => string.Join("、", notes
        .GroupBy(n => n.Note.Sheet, StringComparer.OrdinalIgnoreCase)
        .Select(g =>
        {
            var side = g.Select(n => n.Side).Distinct().Count() == 2 ? "" : $"{g.First().Side}の";
            var count = g.First().Note.Kind == NoteKind.FormulaWithoutValue ? $"（{g.Max(n => n.Note.Count)}件）" : "";
            return $"{side}「{g.Key}」{count}";
        }));

    private static string DescribeCounts(IEnumerable<(string Side, ReadNote Note)> notes) =>
        string.Join("、", notes.Where(n => n.Note.Kind == NoteKind.Picture).Select(n => $"{n.Side}に{n.Note.Count}個"));

    private static string GetText(NoteKind kind) => kind switch
    {
        NoteKind.UnreadablePart => "壊れていて読めない部分",
        NoteKind.Picture => "画像・グラフ・SmartArtなど（その中身は比べていません）",
        NoteKind.UnreadableSheet => "壊れていて読めないシート",
        NoteKind.UnsupportedSheet => "表ではないため比べていないシート",
        NoteKind.Drawing => "画像・グラフ・SmartArtがあるシート（その中身は比べていません）",
        NoteKind.Comment => "メモやコメントがあるシート（その中身は比べていません）",
        NoteKind.FarFormat => "値から離れた場所に、書式だけのセルがあるシート（その書式は比べていません）",
        NoteKind.LegacyFormat => "旧形式（.xls）などのファイル（値だけを比べ、数式・書式・図形は比べていません）",
        _ => "計算結果が保存されていない数式があるシート（数式の文字で比べています）",
    };
}
