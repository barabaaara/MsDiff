using System.Xml.Linq;

namespace MsDiff.Core.Marking;

/// <summary>Officeの部品を書き換えるときの、XMLの扱い方の補助。読み込みと同じく、名前空間ではなく名前だけで見分ける。</summary>
internal static class XElementExtensions
{
    public static string? GetLocalAttribute(this XElement element, string name) => element.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value;

    public static XElement? Child(this XElement element, string name) => element.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>
    /// 設定の要素を、決められた順番の位置に入れる。同じ名前のものがあれば置き換える。
    /// 順番が違うと、Officeが「壊れている」とみなすことがある。
    /// </summary>
    /// <param name="order">要素の名前を、仕様で決められた順に並べたもの。</param>
    public static void SetInOrder(this XElement parent, XElement child, string[] order)
    {
        parent.Elements().Where(e => e.Name.LocalName == child.Name.LocalName).Remove();
        var position = Array.IndexOf(order, child.Name.LocalName);
        var next = parent.Elements().FirstOrDefault(e => Array.IndexOf(order, e.Name.LocalName) is var index && (index < 0 || index > position));
        if (next is null) parent.Add(child);
        else next.AddBeforeSelf(child);
    }
}
