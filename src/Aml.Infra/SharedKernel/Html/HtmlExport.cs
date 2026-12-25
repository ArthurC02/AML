using AngleSharp.Dom;
using AngleSharp.Html.Dom;

namespace Aml.Infra.SharedKernel.Html;

public static class HtmlExport
{
    public enum PairLayout { Lines, ColonLines, Tab }

    public sealed record Dialect(PairLayout Pair, bool HeadedSections);

    public static readonly Dialect Plain = new(PairLayout.Lines, false);

    public static string ToExportText(string html, Dialect dialect) =>
        Export(HtmlParse.Parse((parser, ct) => parser.ParseDocumentAsync(html, ct)), dialect);

    private static string Export(IHtmlDocument doc, Dialect dialect)
    {
        var root = doc.Body ?? (INode)doc;
        NestingDepth.Check(root);
        return new ExportWalk(doc, dialect).Read(root);
    }
}
