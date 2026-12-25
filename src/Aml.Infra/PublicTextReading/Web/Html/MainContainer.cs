using AngleSharp.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>The container that holds the main text, by Readability's scoring (external-sources.md#main-text-of-a-web-page).</summary>
internal static class MainContainer
{
    private const int MinParagraph = 20;
    private const string ParagraphLike = "p,pre,td,li,dd,blockquote,div,span,font,section,article";

    public static IElement? Best(IElement body, Dictionary<IElement, ElementCounts> counts)
    {
        var scores = new Dictionary<IElement, double>();
        foreach (var e in body.QuerySelectorAll(ParagraphLike)) ScoreParagraph(e, scores, counts);
        return scores.Count == 0 ? null : scores.MaxBy(s => s.Value * (1 - counts[s.Key].LinkDensity)).Key;
    }

    /// <summary>In document order, those that are mostly links left out.</summary>
    public static List<IElement> Paragraphs(IElement root, Dictionary<IElement, ElementCounts> counts) =>
        root.QuerySelectorAll(ParagraphLike).Where(e => OwnText(e, counts) >= MinParagraph && counts[e].LinkDensity <= 0.5).ToList();

    private static void ScoreParagraph(IElement e, Dictionary<IElement, double> scores, Dictionary<IElement, ElementCounts> counts)
    {
        if (OwnText(e, counts) < MinParagraph || e.ParentElement is not { } parent) return;
        var c = counts[e];
        GiveScore(parent, 1 + c.Commas + Math.Min(c.Visible / 100, 3), scores, counts);
    }

    // Not above the body: <html> has no counts.
    private static void GiveScore(IElement parent, int score, Dictionary<IElement, double> scores, Dictionary<IElement, ElementCounts> counts)
    {
        scores[parent] = scores.GetValueOrDefault(parent) + score;
        if (parent.ParentElement is { } grand && counts.ContainsKey(grand)) scores[grand] = scores.GetValueOrDefault(grand) + score / 2.0;
    }

    // Characters written in the element itself or its inline children (text set in a div with <br>, not in <p>, counts).
    private static int OwnText(IElement e, Dictionary<IElement, ElementCounts> counts)
    {
        var n = 0;
        foreach (var child in e.ChildNodes) n += InlineVisible(child, counts);
        return n;
    }

    private static int InlineVisible(INode child, Dictionary<IElement, ElementCounts> counts) => child switch
    {
        IText t => ElementCounts.VisibleIn(t.Data),
        IElement c when !TextLines.Blocks.Contains(c.LocalName) => counts.GetValueOrDefault(c).Visible,
        _ => 0,
    };
}
