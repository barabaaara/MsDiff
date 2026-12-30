using System.Xml.Linq;

namespace MsDiff.Core.Marking;

/// <summary>Wordの変更履歴を、すべて承諾した状態にする。簡易表示の比較と、条件を揃えるために使う。</summary>
internal static class RevisionAcceptor
{
    /// <summary>変更前の書式と、移動や挿入の範囲を示す印。</summary>
    private static readonly HashSet<string> Records =
    [
        "rPrChange", "pPrChange", "sectPrChange", "tblPrChange", "tblPrExChange", "tblGridChange", "trPrChange", "tcPrChange", "numberingChange",
        "moveFromRangeStart", "moveFromRangeEnd", "moveToRangeStart", "moveToRangeEnd",
        "customXmlInsRangeStart", "customXmlInsRangeEnd", "customXmlDelRangeStart", "customXmlDelRangeEnd",
        "customXmlMoveFromRangeStart", "customXmlMoveFromRangeEnd", "customXmlMoveToRangeStart", "customXmlMoveToRangeEnd",
    ];

    private static bool IsDeletion(XElement element) => element.Name.LocalName is "del" or "moveFrom" or "cellDel";

    public static void Accept(XElement root)
    {
        root.Descendants().Where(e => Records.Contains(e.Name.LocalName)).Remove();
        var changes = root.Descendants().Where(e => IsDeletion(e) || e.Name.LocalName is "ins" or "moveTo" or "cellIns" or "cellMerge").ToList();
        var joined = new List<XElement>();
        var deleted = new List<XElement>();
        var inserted = new List<XElement>();
        foreach (var change in changes)
        {
            switch (change.Parent?.Name.LocalName)
            {
                case "trPr" or "tcPr": // 行、またはセルそのものの、挿入か削除の印
                    if (IsDeletion(change)) deleted.Add(change.Parent.Parent!);
                    else deleted.Add(change);
                    break;
                case "rPr": // 段落の区切りの、挿入か削除の印
                    if (IsDeletion(change) && change.Ancestors().FirstOrDefault(e => e.Name.LocalName == "p") is { } paragraph) joined.Add(paragraph);
                    deleted.Add(change);
                    break;
                case "ctrlPr" or "numPr":
                    deleted.Add(change);
                    break;
                default:
                    if (IsDeletion(change)) deleted.Add(change);
                    else inserted.Add(change);
                    break;
            }
        }

        foreach (var element in deleted.Where(e => e.Parent is not null)) element.Remove();
        foreach (var element in inserted.Where(e => e.Parent is not null))
        {
            var nodes = element.Nodes().ToList();
            element.RemoveNodes(); // 親があるまま移すと、複製されてしまう
            element.ReplaceWith(nodes);
        }

        foreach (var paragraph in joined.Where(p => p.Parent is not null)) JoinToNext(paragraph);

        // 行がすべて削除された表は残せない。表の後の段落は残るので、セルや本文が空になることはない
        root.Descendants().Where(e => e.Name.LocalName == "tbl" && e.Descendants().All(d => d.Name.LocalName != "tr")).Remove();
    }

    /// <summary>区切りが削除された段落の中身を、次の段落の先頭に移す。書式は次の段落のものになる。</summary>
    private static void JoinToNext(XElement paragraph)
    {
        var content = paragraph.Elements().Where(e => e.Name.LocalName != "pPr").ToList();
        var next = paragraph.ElementsAfterSelf().FirstOrDefault(e => !e.Name.LocalName.StartsWith("bookmark", StringComparison.Ordinal));
        if (next?.Name.LocalName == "sdt") next = next.Descendants().FirstOrDefault(e => e.Name.LocalName is "p" or "tbl"); // コンテンツ コントロールの中の、最初の段落
        if (next?.Name.LocalName == "p")
        {
            foreach (var element in content) element.Remove();
            if (next.Child("pPr") is { } properties) properties.AddAfterSelf(content);
            else next.AddFirst(content);
            paragraph.Remove();
        }
        else if (next is not null && next.Name.LocalName != "sectPr" && content.Count == 0)
        {
            paragraph.Remove(); // 次が表のとき
        }
    }
}
