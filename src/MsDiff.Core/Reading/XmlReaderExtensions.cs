using System.Text;
using System.Xml;

namespace MsDiff.Core.Reading;

/// <summary>Officeの部品を読むときの、XMLの読み方の補助。要素と属性は、名前空間ではなく名前だけで見分ける。</summary>
internal static class XmlReaderExtensions
{
    /// <summary>
    /// 今の要素の中にある要素の名前を、入れ子の内側も含めて順に返す。
    /// 受け取った側が、その要素の終わりまで読み進めてもよい。
    /// </summary>
    public static IEnumerable<string> ReadElements(this XmlReader reader)
    {
        if (reader.IsEmptyElement) yield break;
        var depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType == XmlNodeType.Element) yield return reader.LocalName;
        }
    }

    /// <summary>今の要素の終わりまで読み飛ばす。次のReadで、続きの要素に進める。</summary>
    public static void SkipContent(this XmlReader reader)
    {
        if (reader.NodeType != XmlNodeType.Element || reader.IsEmptyElement) return;
        var depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
        }
    }

    /// <summary>今の要素の中の文字を足し、要素の終わりまで進む。</summary>
    public static void ReadTextTo(this XmlReader reader, StringBuilder text)
    {
        if (reader.IsEmptyElement) return;
        var depth = reader.Depth;
        while (reader.Read() && reader.Depth > depth)
        {
            if (reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace) text.Append(reader.Value);
        }
    }

    /// <summary>名前空間によらず、指定した名前の属性を返す。</summary>
    public static string? GetLocalAttribute(this XmlReader reader, string name)
    {
        string? value = null;
        for (var found = reader.MoveToFirstAttribute(); found; found = reader.MoveToNextAttribute())
        {
            if (reader.LocalName == name) value = reader.Value;
        }

        reader.MoveToElement();
        return value;
    }

    /// <summary>付いているだけで有効になる設定（<c>w:titlePg</c> など）が、有効か。</summary>
    public static bool IsOn(this XmlReader reader) => reader.GetLocalAttribute("val") is null or "1" or "true" or "on";

    /// <summary>関係のID（<c>r:id</c>）。名前空間の付かない <c>id</c> とは区別する。</summary>
    public static string? GetRelationshipId(this XmlReader reader)
    {
        string? value = null;
        for (var found = reader.MoveToFirstAttribute(); found; found = reader.MoveToNextAttribute())
        {
            if (reader.LocalName == "id" && reader.Prefix != "") value ??= reader.Value;
        }

        reader.MoveToElement();
        return value;
    }
}
