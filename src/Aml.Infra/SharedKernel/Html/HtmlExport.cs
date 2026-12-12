using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.SharedKernel.Html;

/// <summary>
/// Turns a supplied HTML page into the .txt export layout of the same file, so one field mapping serves both formats.
/// ponytail: assumes the pages use the export's own labels (no HTML sample yet); add a label map per template version
/// when the samples arrive (open question: stable HTML schemas). Hiding by stylesheet class is not seen.
/// </summary>
public static class HtmlExport
{
    /// <summary>How a two-cell label/value row is written: label and value on two lines, the label with " ：" then the
    /// value on its own line, or label and value on one line split by a tab.</summary>
    public enum PairLayout { Lines, ColonLines, Tab }

    /// <summary>An export file's layout; with <paramref name="HeadedSections"/> headings are not written and a headed table is
    /// a section ("heading:" then its rows). Which file is written in which layout is the reader's knowledge.</summary>
    public sealed record Dialect(PairLayout Pair, bool HeadedSections);

    public static readonly Dialect Plain = new(PairLayout.Lines, false);

    /// <summary>A page already decoded (<see cref="TextFiles.Decode"/>): its meta charset is not followed.</summary>
    public static string ToExportText(string html, Dialect dialect) =>
        Export(HtmlParse.Parse((parser, ct) => parser.ParseDocumentAsync(html, ct)), dialect);

    private static string Export(IHtmlDocument doc, Dialect dialect)
    {
        var root = doc.Body ?? (INode)doc;
        NestingDepth.Check(root);
        return new ExportWalk(doc, dialect).Read(root);
    }
}
