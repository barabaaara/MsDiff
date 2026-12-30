using System.Xml.Linq;
using MsDiff.Core.Reading;

namespace MsDiff.Core.Marking;

/// <summary>段落の中の文字に、背景色を付ける。段落の一部だけに付けると、折り返しの位置が変わるおそれがあるため、段落全体に付ける。</summary>
internal static class RunMarker
{
    /// <summary>文字の書式の並び順（ISO/IEC 29500）。</summary>
    private static readonly string[] WordOrder =
    [
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint", "noProof",
        "snapToGrid", "vanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect", "bdr", "shd",
        "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath",
    ];

    private static readonly string[] SlideOrder =
    [
        "ln", "noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill", "effectLst", "effectDag", "highlight", "uLnTx", "uLn",
        "uFillTx", "uFill", "latin", "ea", "cs", "sym", "hlinkClick", "hlinkMouseOver", "rtl", "extLst",
    ];

    private static readonly string[] SlideFills = ["noFill", "solidFill", "gradFill", "blipFill", "pattFill", "grpFill"];

    /// <param name="keepsText">文字の色を変えないか。変えるときは、白い文字でも読めるように黒にする。</param>
    public static void Mark(XElement paragraph, FileKind kind, uint color, bool keepsText = false)
    {
        foreach (var run in FindRuns(paragraph, kind))
        {
            if (kind == FileKind.Word) MarkWord(run, color, keepsText);
            else MarkSlide(run, color);
        }
    }

    /// <summary>段落そのものの、文字を含む部分。図形の中の段落は除く。</summary>
    private static List<XElement> FindRuns(XElement parent, FileKind kind)
    {
        var result = new List<XElement>();
        Add(parent);
        return result;

        void Add(XElement element)
        {
            foreach (var child in element.Elements())
            {
                var name = child.Name.LocalName;
                if (name is "txbxContent" or "del" or "moveFrom" or "pPr" or "rPr" or "sdtPr") continue;
                if (child.Name.Namespace == parent.Name.Namespace && (name == "r" || (name == "fld" && kind != FileKind.Word)) && HasText(child)) result.Add(child);
                else Add(child);
            }
        }

        static bool HasText(XElement run) => run.Elements().Any(e => e.Name.LocalName is "t" or "tab" or "sym" or "noBreakHyphen");
    }

    private static void MarkWord(XElement run, uint color, bool keepsText)
    {
        var w = run.Name.Namespace;
        var properties = GetProperties(run, w + "rPr");
        properties.Elements().Where(e => e.Name.LocalName is "highlight" or "shd").Remove();
        properties.SetInOrder(new XElement(w + "shd", new XAttribute(w + "val", "clear"), new XAttribute(w + "color", "auto"), new XAttribute(w + "fill", $"{color:X6}")), WordOrder);
        if (keepsText) return;
        properties.Elements().Where(e => e.Name.LocalName is "textFill" or "textOutline").Remove(); // 文字の色より優先される、新しい書式
        properties.SetInOrder(new XElement(w + "color", new XAttribute(w + "val", "000000")), WordOrder);
    }

    private static void MarkSlide(XElement run, uint color)
    {
        var a = run.Name.Namespace;
        var properties = GetProperties(run, a + "rPr");
        properties.Elements().Where(e => SlideFills.Contains(e.Name.LocalName)).Remove();
        properties.SetInOrder(new XElement(a + "solidFill", new XElement(a + "srgbClr", new XAttribute("val", "000000"))), SlideOrder);
        properties.SetInOrder(new XElement(a + "highlight", new XElement(a + "srgbClr", new XAttribute("val", $"{color:X6}"))), SlideOrder);
    }

    private static XElement GetProperties(XElement run, XName name)
    {
        if (run.Element(name) is { } existing) return existing;
        var properties = new XElement(name);
        run.AddFirst(properties);
        return properties;
    }

    /// <summary>白に近い背景色を付けても、見た目が変わらない段落か。もともと背景色があるものは避ける。</summary>
    /// <param name="shadedStyles">背景色の付いたスタイル。</param>
    public static bool CanAnchor(XElement paragraph, IReadOnlySet<string> shadedStyles)
    {
        var runs = FindRuns(paragraph, FileKind.Word);
        if (runs.Count == 0 || runs.Exists(r => HasShading(r.Child("rPr")) || r.Child("rPr")?.Child("highlight") is not null)) return false;
        if (HasShading(paragraph.Child("pPr")) || UsesShadedStyle(paragraph.Child("pPr"), "pStyle")) return false;
        foreach (var ancestor in paragraph.Ancestors())
        {
            if (ancestor.Name.LocalName == "tc" && HasShading(ancestor.Child("tcPr"))) return false;
            if (ancestor.Name.LocalName == "tr" && HasShading(ancestor.Child("trPr"))) return false;
            if (ancestor.Name.LocalName != "tbl" || ancestor.Child("tblPr") is not { } table) continue;
            if (HasShading(table) || UsesShadedStyle(table, "tblStyle")) return false;
        }

        return true;

        bool UsesShadedStyle(XElement? properties, string name) => properties?.Child(name)?.GetLocalAttribute("val") is { } style && shadedStyles.Contains(style);
    }

    private static bool HasShading(XElement? properties) => properties?.Child("shd") is { } shading && IsColored(shading);

    /// <summary>背景色の設定（<c>w:shd</c>）が、白以外の色か。</summary>
    public static bool IsColored(XElement shading) =>
        shading.GetLocalAttribute("fill") is not (null or "auto" or "FFFFFF") || shading.GetLocalAttribute("themeFill") is not null || shading.GetLocalAttribute("val") is not (null or "clear" or "nil");
}
