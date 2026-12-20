using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

internal static class CourtOrderSteps
{
    private static readonly (NewsEventType Step, System.Text.RegularExpressions.Regex Words)[] OrderSteps =
    [
        (NewsEventType.Conviction, new("處(?:有期徒刑|拘役|罰金|無期徒刑|死刑)|免刑")),
        (NewsEventType.Fine, new("(?:併科|處|(?<!易)科)[^，。；、]{0,20}?(?<!易科)罰金")),
        (NewsEventType.Confiscation, new("(?<!不予)(?<!不)(?<!毋庸)(?<!無庸)沒收|追徵")),
        (NewsEventType.Acquittal, new("無罪")),
    ];
    private static readonly System.Text.RegularExpressions.Regex OrderEnd = new("^(?:犯罪)?(?:事實|理由).{0,12}$");

    // The order (主文 to the 事實 / 理由 heading) has a fixed form, read by rule; it alone gives a sentenced defendant's fine
    // and confiscation, as the event model gives those the reasons discuss to all.
    internal static Dictionary<int, HashSet<NewsEventType>> Order(List<string> sentences, List<TaggedEntity> entities, List<int> defendants)
    {
        var stated = new Dictionary<int, HashSet<NewsEventType>>();
        var start = CourtOrder.Heading(sentences);
        var end = start < 0 ? -1 : sentences.FindIndex(start + 1, s => OrderEnd.IsMatch(TextSpacing.RemoveWhiteSpace(s)));
        List<int> last = [];
        for (var k = start + 1; k < end; k++)
        {
            var s = sentences[k];
            var named = defendants.Where(i => entities[i].Forms.Any(f => s.Contains(f, StringComparison.Ordinal))).ToList();
            last = named.Count > 0 ? named : last;
            AddSteps(stated, last, StepsStated(s));
        }
        return stated;
    }

    private static void AddSteps(Dictionary<int, HashSet<NewsEventType>> stated, List<int> defendants, List<NewsEventType> steps)
    {
        if (steps.Count == 0) return;
        foreach (var i in defendants) (stated.TryGetValue(i, out var set) ? set : stated[i] = []).UnionWith(steps);
    }

    private static List<NewsEventType> StepsStated(string sentence) => [.. OrderSteps.Where(x => x.Words.IsMatch(sentence)).Select(x => x.Step)];

    private static readonly NewsEventType[] OrderedOnly = [NewsEventType.Fine, NewsEventType.Confiscation];

    /// <summary>A defendant the order sentences or acquits keeps a fine or confiscation only when the order gives it.</summary>
    internal static void KeepOrdered(EventAnswers.ListedEvents listed, HashSet<NewsEventType> steps)
    {
        if (!steps.Contains(NewsEventType.Conviction) && !steps.Contains(NewsEventType.Acquittal)) return;
        foreach (var step in OrderedOnly.Where(s => !steps.Contains(s))) listed.Remove((step, NewsCertainty.Stated));
    }
}
