using Aml.Core.SharedKernel;
using static Aml.Core.PublicTextReading.EventQuestions;
using static Aml.Core.PublicTextReading.TaggedEntities;

namespace Aml.Core.PublicTextReading;

internal static class EventAnswers
{
    public const double EventThreshold = 0.4;

    // A whole-case sentence counts only for a suspect already given an event of their own, or a defendant a judgment lists.
    internal static List<SaidOverSentences> Said(List<Entity> entities, List<Question> asked, IReadOnlyList<IReadOnlyDictionary<string, float>> answers,
        List<int> defendants, bool release)
    {
        var said = entities.Select(_ => new SaidOverSentences()).ToList();
        var many = asked.Where(q => q.Whole && !q.CaseOnly).Select(q => q.Entity).Distinct().Count() > ManySuspects;
        foreach (var (q, labels) in asked.Zip(answers).Where(x => !x.First.Whole))
            said[q.Entity].Add(q, labels, IsOrganisation(entities[q.Entity].Role), many, release);
        var anchored = said.Select((d, i) => defendants.Contains(i) || d.ListsAny).ToList();
        foreach (var (q, labels) in asked.Zip(answers).Where(x => x.First.Whole && anchored[x.First.Entity]))
            said[q.Entity].Add(q, labels, IsOrganisation(entities[q.Entity].Role), many, release);
        return said;
    }

    private static bool Gives(Question q, NewsEventType type, bool organisation, bool manySuspects, bool release) =>
        (!organisation || OrganisationSteps.Contains(type))
        && (!q.Whole || !manySuspects || WholeCaseSteps.Contains(type))
        && (!q.CaseOnly || WholeCaseSteps.Contains(type))
        && !(release && type == NewsEventType.PriorRecord && RulingBelow.IsMatch(q.Sentence));

    /// <summary>Noisy-or over the sentences (1 − Π(1 − p)): several weak sentences together can list a label.</summary>
    internal sealed class SaidOverSentences
    {
        private readonly Dictionary<(NewsEventType, NewsCertainty), (double None, double Top, string Quote)> _labels = [];

        public void Add(Question q, IReadOnlyDictionary<string, float> answer, bool organisation, bool manySuspects, bool release)
        {
            foreach (var (label, p) in answer) Add(q, label, p, organisation, manySuspects, release);
        }

        private void Add(Question q, string label, float p, bool organisation, bool manySuspects, bool release)
        {
            if (Label(label) is not { } key || !Gives(q, key.Type, organisation, manySuspects, release)) return;
            var (none, top, quote) = _labels.TryGetValue(key, out var f) ? f : (1.0, -1.0, "");
            _labels[key] = (none * (1 - p), Math.Max(top, p), p > top ? Quote(q.Sentence) : quote);
        }

        public bool ListsAny => _labels.Values.Any(v => 1 - v.None >= EventThreshold);

        public ListedEvents Listed() => new(_labels.Where(x => 1 - x.Value.None >= EventThreshold).ToDictionary(x => x.Key, x => (1 - x.Value.None, x.Value.Quote)));
    }

    internal sealed class ListedEvents(Dictionary<(NewsEventType, NewsCertainty), (double P, string Quote)> events)
    {
        private static readonly NewsEventType[] OrderedOnly = [NewsEventType.Fine, NewsEventType.Confiscation];

        /// <summary>A table row reuses the text questions' words, so it replaces a listed label only when stronger.</summary>
        public void KeepStronger(IReadOnlyDictionary<string, float> answer, string quote)
        {
            foreach (var (label, p) in answer) KeepStronger(label, p, quote);
        }

        private void KeepStronger(string label, float p, string quote)
        {
            if (p >= EventThreshold && Label(label) is { } key && p > events.GetValueOrDefault(key).P) events[key] = (p, quote);
        }

        /// <summary>An appeal filed and dismissed is one event.</summary>
        public void DropFiledAppeal(bool release)
        {
            if (events.TryGetValue((NewsEventType.Appeal, NewsCertainty.Negated), out var dismissed) && events.TryGetValue((NewsEventType.Appeal, NewsCertainty.Stated), out var filed)
                && dismissed.P >= 0.95 && (release || dismissed.P >= filed.P)) events.Remove((NewsEventType.Appeal, NewsCertainty.Stated));
        }

        /// <summary>A defendant the order sentences or acquits keeps a fine or confiscation only when the order gives it.</summary>
        public void KeepOrdered(HashSet<NewsEventType> steps)
        {
            if (!steps.Contains(NewsEventType.Conviction) && !steps.Contains(NewsEventType.Acquittal)) return;
            foreach (var step in OrderedOnly.Where(s => !steps.Contains(s))) events.Remove((step, NewsCertainty.Stated));
        }

        public List<NewsModelEvent> Ordered() => events.OrderByDescending(v => v.Value.P).ThenBy(v => v.Key)
            .Select(v => new NewsModelEvent(v.Key.Item1, v.Key.Item2, Math.Round(v.Value.P, 2), v.Value.Quote)).ToList();
    }

    // An organisation is not arrested, questioned, detained or bailed.
    private static readonly HashSet<NewsEventType> OrganisationSteps =
    [
        NewsEventType.Investigation, NewsEventType.Search, NewsEventType.Indictment, NewsEventType.Conviction, NewsEventType.Fine,
        NewsEventType.RegulatoryPenalty, NewsEventType.AssetRestraint, NewsEventType.Confiscation,
    ];

    // With more suspects an unnamed sentence gives only the whole-case steps: an unnamed arrest is about some of them.
    private const int ManySuspects = 5;
    private static readonly HashSet<NewsEventType> WholeCaseSteps = [NewsEventType.Investigation, NewsEventType.Referral];

    // A release's sentence on the ruling below is this case's earlier instance, not a prior record.
    private static readonly System.Text.RegularExpressions.Regex RulingBelow = new("前經[^，。；,;]{0,12}法院");

    private static string Quote(string s) => TextCharacters.Head(s, MaxQuote);

    private static (NewsEventType Type, NewsCertainty Certainty)? Label(string label)
    {
        if (label == "prior") return (NewsEventType.PriorRecord, NewsCertainty.Stated);
        var dash = label.IndexOf('-', StringComparison.Ordinal);
        var certainty = dash < 0 ? NewsCertainty.Stated : Enum.TryParse<NewsCertainty>(label[(dash + 1)..], out var c) ? c : (NewsCertainty?)null;
        return certainty is { } k && Enum.TryParse<NewsEventType>(dash < 0 ? label : label[..dash], out var t) ? (t, k) : null;
    }
}
