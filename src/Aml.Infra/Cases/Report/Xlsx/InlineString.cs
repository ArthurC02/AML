using System.Globalization;
using System.Text;
using System.Xml;
using static Aml.Infra.Cases.Report.Xlsx.OpenXmlNamespaces;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static partial class InlineString
{
    public const int MaxCellText = 32_767;
    public const string CutNote = "…（已截斷，全文見 API）";

    internal static void Write(XmlWriter x, string text, int style)
    {
        x.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
        x.WriteAttributeString("t", "inlineStr");
        x.WriteStartElement("is", Main);
        x.WriteStartElement("t", Main);
        x.WriteAttributeString("xml", "space", null, "preserve");
        x.WriteString(Escaped(CellText(text)));
        x.WriteEndElement();
        x.WriteEndElement();
    }

    /// <summary>The text as a cell holds it: without characters XML cannot carry, and within Excel's length per cell.</summary>
    public static string CellText(string text)
    {
        var kept = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length) i += KeepXmlChar(text, i, kept);
        if (kept.Length <= MaxCellText) return kept.ToString();
        var cut = MaxCellText - CutNote.Length;
        if (char.IsHighSurrogate(kept[cut - 1])) cut--; // never split a pair
        return kept.ToString(0, cut) + CutNote;
    }

    // Keeps a surrogate pair whole, drops a lone surrogate and any other character XML cannot carry; returns the characters read.
    private static int KeepXmlChar(string text, int i, StringBuilder kept)
    {
        var ch = text[i];
        if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
        {
            kept.Append(ch).Append(text[i + 1]);
            return 2;
        }
        if (XmlConvert.IsXmlChar(ch)) kept.Append(ch);
        return 1;
    }

    /// <summary>
    /// Excel reads <c>_xHHHH_</c> in cell text as an escaped character (ST_Xstring), so text that holds one literally
    /// escapes its underscore as <c>_x005F_</c>; the cell then shows the text as given.
    /// </summary>
    public static string Escaped(string text) => EscapeLike().Replace(text, "_x005F_$1");

    [System.Text.RegularExpressions.GeneratedRegex("_(x[0-9A-Fa-f]{4}_)")]
    private static partial System.Text.RegularExpressions.Regex EscapeLike();
}
