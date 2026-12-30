using System.Xml.Linq;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Marking;

/// <summary>部品の中の段落を、読み込みのとき（DocxReaderとPptxReader）と同じ数え方で並べる。</summary>
internal static class SourceParagraphs
{
    /// <returns>
    /// 番号ごとの段落。図形の新旧2種類の書き方がある部分では、新しい書き方の段落の後に、対応する古い書き方の段落も入る。
    /// </returns>
    public static List<List<XElement>> Find(XElement root, FileKind kind)
    {
        var result = new List<List<XElement>>();
        if (kind == FileKind.Word) FindInBlocks(root, result);
        else FindInShapes(root, result);
        return result;
    }

    // ---- Word ----

    private static void FindInBlocks(XElement parent, List<List<XElement>> result)
    {
        foreach (var child in parent.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "p":
                    result.Add([child]);
                    FindTextBoxes(child, result);
                    break;
                case "footnote" or "endnote" when child.GetLocalAttribute("type") is not (null or "normal"):
                case "Fallback" or "del" or "moveFrom" or "sdtPr" or "sdtEndPr":
                    break;
                default:
                    FindInBlocks(child, result);
                    break;
            }
        }
    }

    /// <summary>段落の中にある、図形の中の段落。</summary>
    private static void FindTextBoxes(XElement parent, List<List<XElement>> result)
    {
        var first = result.Count;
        foreach (var child in parent.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "txbxContent":
                    FindInBlocks(child, result);
                    break;
                case "Fallback":
                    AddFallback(child, result, first);
                    break;
                case "del" or "moveFrom" or "delText" or "instrText" or "delInstrText" or "rt" or "rubyPr" or "rPr" or "sdtPr" or "sdtEndPr":
                    break;
                default:
                    FindTextBoxes(child, result);
                    break;
            }
        }
    }

    /// <summary>古い書き方の段落を、同じ順番の、新しい書き方の段落に組み合わせる。</summary>
    private static void AddFallback(XElement fallback, List<List<XElement>> result, int first)
    {
        var copies = new List<List<XElement>>();
        FindTextBoxes(fallback, copies);
        for (var i = 0; i < copies.Count && first + i < result.Count; i++) result[first + i].AddRange(copies[i]);
    }

    // ---- PowerPoint ----

    private static void FindInShapes(XElement parent, List<List<XElement>> result)
    {
        foreach (var child in parent.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "sp" or "graphicFrame":
                    FindInShape(child, result);
                    break;
                case "pic" or "Fallback" or "extLst":
                    break;
                default:
                    FindInShapes(child, result);
                    break;
            }
        }
    }

    private static void FindInShape(XElement parent, List<List<XElement>> result)
    {
        foreach (var child in parent.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "p":
                    result.Add([child]);
                    break;
                case "chart" or "relIds" or "oleObj" or "Fallback" or "extLst" or "tblPr":
                    break;
                default:
                    FindInShape(child, result);
                    break;
            }
        }
    }
}
