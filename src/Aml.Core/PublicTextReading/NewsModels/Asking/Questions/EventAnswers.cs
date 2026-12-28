using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal readonly record struct EventStep(NewsEventType Type, NewsCertainty Certainty);

internal readonly record struct ListedEvent(double P, string Quote);

internal static class EventAnswers
{
    public const double EventThreshold = 0.4;
    internal const float EventThresholdAsFloat = .4f;

    internal static bool Strong(double p) => p >= EventThreshold;

    internal static bool Contrary(IReadOnlyDictionary<string, float> answer, string type) =>
        answer.Any(x => x.Key.StartsWith(type + "-", StringComparison.Ordinal) && Strong(x.Value));

    internal static List<SaidOverSentences> Said(EventRoster roster, List<int> defendants)
    {
        var said = roster.Entities.Select(_ => new SaidOverSentences()).ToList();
        var many = roster.Questions.Where(q => q.Whole && !q.CaseOnly).Select(q => q.Entity).Distinct().Count() > ManySuspects;
        StepLimits Limits(Question q) => new(Organisation: roster.Entities[q.Entity].Organisation, ManySuspects: many, Release: roster.Release);
        foreach (var (q, labels) in roster.Answered.Where(x => !x.Question.Whole))
            said[q.Entity].Add(q, labels, Limits(q));
        var anchored = said.Select((d, i) => defendants.Contains(i) || d.ListsAny).ToList();
        foreach (var (q, labels) in roster.Answered.Where(x => x.Question.Whole && anchored[x.Question.Entity]))
            said[q.Entity].Add(q, labels, Limits(q));
        return said;
    }

    internal readonly record struct StepLimits(bool Organisation, bool ManySuspects, bool Release)
    {
        internal bool Gives(Question q, NewsEventType type) =>
            (!Organisation || OrganisationSteps.Contains(type))
            && (!q.Whole || !ManySuspects || WholeCaseSteps.Contains(type))
            && (!q.CaseOnly || WholeCaseSteps.Contains(type))
            && !(Release && type == NewsEventType.PriorRecord && RulingBelow.IsMatch(q.Sentence));
    }

    internal sealed class SaidOverSentences
    {
        private readonly Dictionary<EventStep, (double None, double Top, string Quote)> _labels = [];

        public void Add(Question q, IReadOnlyDictionary<string, float> answer, StepLimits limits)
        {
            foreach (var (key, p) in answer.Select(x => (Key: Label(x.Key), P: x.Value)).Where(x => x.Key is { } key && limits.Gives(q, key.Type)))
                Add(key!.Value, p, q.Sentence);
        }

        private void Add(EventStep step, float p, string sentence)
        {
            var (none, top, quote) = _labels.TryGetValue(step, out var f) ? f : (1.0, -1.0, "");
            _labels[step] = (none * (1.0 - p), Math.Max(top, p), p > top ? TextCharacters.Head(sentence, MaxQuote) : quote);
        }

        public bool ListsAny => _labels.Values.Any(v => 1 - v.None >= EventThreshold);

        public ListedEvents Listed() => new(_labels.Where(x => 1 - x.Value.None >= EventThreshold).ToDictionary(x => x.Key, x => new ListedEvent(1 - x.Value.None, x.Value.Quote)));
    }

    internal sealed class ListedEvents(Dictionary<EventStep, ListedEvent> events)
    {
        internal IReadOnlyCollection<EventStep> Steps => events.Keys;

        internal bool Contains(NewsEventType type) => events.Keys.Any(s => s.Type == type);

        internal bool Contains(EventStep step) => events.ContainsKey(step);

        internal bool States(NewsEventType type, string sentence) =>
            events.TryGetValue(new(type, NewsCertainty.Stated), out var stated) && stated.Quote == sentence;

        internal void Remove(EventStep step) => events.Remove(step);

        internal void Add(EventStep step, ListedEvent listed) => events.Add(step, listed);

        internal void AddStated(NewsEventType type, float probability, string quote) => events.Add(new(type, NewsCertainty.Stated), new(probability, quote));

        internal void DropUnsupported(NewsEventType type, IEnumerable<(Question Question, float Score)> rows, Func<Question, bool> excluded)
        {
            if (!events.TryGetValue(new(type, NewsCertainty.Stated), out var stated)) return;
            var strong = rows.Where(r => Strong(r.Score)).ToList();
            if (strong.Any(r => TextCharacters.Head(r.Question.Sentence, MaxQuote) == stated.Quote) && strong.All(r => excluded(r.Question)) &&
                !Strong(1 - rows.Where(r => !Strong(r.Score)).Aggregate(1d, (none, r) => none * (1.0 - r.Score))))
                events.Remove(new(type, NewsCertainty.Stated));
        }

        internal void DropFiledAppeal(bool release)
        {
            if (events.TryGetValue(new(NewsEventType.Appeal, NewsCertainty.Negated), out var dismissed) && events.TryGetValue(new(NewsEventType.Appeal, NewsCertainty.Stated), out var filed)
                && dismissed.P >= 0.95 && (release || dismissed.P >= filed.P)) events.Remove(new(NewsEventType.Appeal, NewsCertainty.Stated));
        }

        public void KeepStronger(IReadOnlyDictionary<string, float> answer, string quote)
        {
            foreach (var (label, p) in answer) KeepStronger(label, p, quote);
        }

        private void KeepStronger(string label, float p, string quote)
        {
            if (p >= EventThreshold && Label(label) is { } step && p > events.GetValueOrDefault(step).P) events[step] = new(p, quote);
        }

        public List<NewsModelEvent> Ordered() => events.OrderByDescending(v => v.Value.P).ThenBy(v => v.Key.Type).ThenBy(v => v.Key.Certainty)
            .Select(v => new NewsModelEvent(v.Key.Type, v.Key.Certainty, Math.Round(v.Value.P, 2), v.Value.Quote)).ToList();
    }

    private static readonly HashSet<NewsEventType> OrganisationSteps =
    [
        NewsEventType.Investigation, NewsEventType.Search, NewsEventType.Indictment, NewsEventType.Conviction, NewsEventType.Fine,
        NewsEventType.RegulatoryPenalty, NewsEventType.AssetRestraint, NewsEventType.Confiscation,
    ];

    private const int ManySuspects = 5;
    private static readonly HashSet<NewsEventType> WholeCaseSteps = [NewsEventType.Investigation, NewsEventType.Referral];

    private static readonly System.Text.RegularExpressions.Regex RulingBelow = new("前經[^，。；,;]{0,12}法院");

    internal static EventStep? Label(string label)
    {
        if (label == "prior") return new(NewsEventType.PriorRecord, NewsCertainty.Stated);
        var dash = label.IndexOf('-', StringComparison.Ordinal);
        if (dash < 0) return OfType(label, NewsCertainty.Stated);
        return Enum.TryParse<NewsCertainty>(label[(dash + 1)..], out var certainty) ? OfType(label[..dash], certainty) : null;
    }

    private static EventStep? OfType(string type, NewsCertainty certainty) =>
        Enum.TryParse<NewsEventType>(type, out var known) ? new(known, certainty) : null;
}
