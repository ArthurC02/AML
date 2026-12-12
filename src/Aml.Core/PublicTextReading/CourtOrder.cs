using Aml.Core.SharedKernel;
using static Aml.Core.PublicTextReading.TaggedEntities;

namespace Aml.Core.PublicTextReading;

internal static class CourtOrder
{
    // A judgment lists its defendants before 主文; a court's release has no such list, so its defendants are the suspects
    // it writes as 被告 and the name (never 同案被告 or 另案被告, tried elsewhere).
    internal static List<int> Defendants(List<string> sentences, List<Entity> entities, bool release)
    {
        var order = sentences.FindIndex(s => TextSpacing.RemoveWhiteSpace(s) == "主文");
        if (order < 0 && release)
            return [.. Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect" && entities[i].Forms.Any(f => sentences.Any(s => AsDefendant(s, f))))];
        return [.. Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect"
            && sentences.Take(Math.Max(order, 0)).Any(s => entities[i].Forms.Any(f => s.Contains(f, StringComparison.Ordinal))))];
    }

    private static bool AsDefendant(string s, string form)
    {
        var written = "被告" + form;
        var at = s.IndexOf(written, StringComparison.Ordinal);
        while (at >= 0 && TriedElsewhere(s, at)) at = s.IndexOf(written, at + 1, StringComparison.Ordinal);
        return at >= 0;
    }

    private static bool TriedElsewhere(string s, int at) => at >= 2 && s.AsSpan(at - 2, 2) is "同案" or "另案";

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
    internal static Dictionary<int, HashSet<NewsEventType>> Order(List<string> sentences, List<Entity> entities, List<int> defendants)
    {
        var stated = new Dictionary<int, HashSet<NewsEventType>>();
        var start = sentences.FindIndex(s => TextSpacing.RemoveWhiteSpace(s) == "主文");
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
}
