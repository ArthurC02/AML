using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal static class EventAnswers
{
    public const double EventThreshold = 0.4;
    internal const float EventThresholdAsFloat = .4f;

    internal static bool Strong(double p) => p >= EventThreshold;

    /// <summary>A certainty label of the type (Detention-Requested …) at the bar contradicts its plain stated reading.</summary>
    internal static bool Contrary(IReadOnlyDictionary<string, float> answer, string type) =>
        answer.Any(x => x.Key.StartsWith(type + "-", StringComparison.Ordinal) && Strong(x.Value));

    // A whole-case sentence counts only for a suspect already given an event of their own, or a defendant a judgment lists.
    internal static List<SaidOverSentences> Said(List<TaggedEntity> entities, List<Question> asked, IReadOnlyList<IReadOnlyDictionary<string, float>> answers,
        List<int> defendants, bool release)
    {
        var said = entities.Select(_ => new SaidOverSentences()).ToList();
        var many = asked.Where(q => q.Whole && !q.CaseOnly).Select(q => q.Entity).Distinct().Count() > ManySuspects;
        StepLimits Limits(Question q) => new(Organisation: IsOrganisation(entities[q.Entity].Role), ManySuspects: many, Release: release);
        foreach (var (q, labels) in asked.Zip(answers).Where(x => !x.First.Whole))
            said[q.Entity].Add(q, labels, Limits(q));
        var anchored = said.Select((d, i) => defendants.Contains(i) || d.ListsAny).ToList();
        foreach (var (q, labels) in asked.Zip(answers).Where(x => x.First.Whole && anchored[x.First.Entity]))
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

    /// <summary>Noisy-or over the sentences (1 − Π(1 − p)): several weak sentences together can list a label.</summary>
    internal sealed class SaidOverSentences
    {
        private readonly Dictionary<(NewsEventType, NewsCertainty), (double None, double Top, string Quote)> _labels = [];

        public void Add(Question q, IReadOnlyDictionary<string, float> answer, StepLimits limits)
        {
            foreach (var (label, p) in answer) Add(q, label, p, limits);
        }

        private void Add(Question q, string label, float p, StepLimits limits)
        {
            if (Label(label) is not { } key || !limits.Gives(q, key.Type)) return;
            var (none, top, quote) = _labels.TryGetValue(key, out var f) ? f : (1.0, -1.0, "");
            _labels[key] = (none * (1.0 - p), Math.Max(top, p), p > top ? Quote(q.Sentence) : quote);
        }

        public bool ListsAny => _labels.Values.Any(v => 1 - v.None >= EventThreshold);

        public ListedEvents Listed() => new(_labels.Where(x => 1 - x.Value.None >= EventThreshold).ToDictionary(x => x.Key, x => (1 - x.Value.None, x.Value.Quote)));
    }

    internal sealed class ListedEvents(Dictionary<(NewsEventType, NewsCertainty), (double P, string Quote)> events)
    {
        internal bool Contains(NewsEventType type) => events.Keys.Any(k => k.Item1 == type);

        internal bool States(NewsEventType type, string sentence) =>
            events.TryGetValue((type, NewsCertainty.Stated), out var step) && step.Quote == sentence;

        internal bool TryGet((NewsEventType, NewsCertainty) key, out (double P, string Quote) step) => events.TryGetValue(key, out step);

        internal void Remove((NewsEventType, NewsCertainty) key) => events.Remove(key);

        internal IEnumerable<(NewsEventType, NewsCertainty)> Keys => events.Keys;

        internal void Add((NewsEventType, NewsCertainty) key, double p, string quote) => events.Add(key, (p, quote));

        internal void AddStated(NewsEventType type, float probability, string quote) =>
            events.Add((type, NewsCertainty.Stated), (probability, quote));

        /// <summary>A table row reuses the text questions' words, so it replaces a listed label only when stronger.</summary>
        public void KeepStronger(IReadOnlyDictionary<string, float> answer, string quote)
        {
            foreach (var (label, p) in answer) KeepStronger(label, p, quote);
        }

        private void KeepStronger(string label, float p, string quote)
        {
            if (p >= EventThreshold && Label(label) is { } key && p > events.GetValueOrDefault(key).P) events[key] = (p, quote);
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

    internal static string Quote(string s) => TextCharacters.Head(s, MaxQuote);

    internal static (NewsEventType Type, NewsCertainty Certainty)? Label(string label)
    {
        if (label == "prior") return (NewsEventType.PriorRecord, NewsCertainty.Stated);
        var dash = label.IndexOf('-', StringComparison.Ordinal);
        var certainty = dash < 0 ? NewsCertainty.Stated : Enum.TryParse<NewsCertainty>(label[(dash + 1)..], out var c) ? c : (NewsCertainty?)null;
        return certainty is { } k && Enum.TryParse<NewsEventType>(dash < 0 ? label : label[..dash], out var t) ? (t, k) : null;
    }
}
