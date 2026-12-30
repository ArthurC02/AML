using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

internal sealed class EventSubject
{
    private readonly List<LoggedAnswer> calls = [];

    private EventSubject(EventRoster roster, IReadOnlyList<EventAnswers.ListedEvents> listed, int[] actors)
    {
        Actors = actors;
        People = [.. actors.Select(a => roster.Entities[a])];
        Forms = People.SelectMany(e => e.Forms.Prepend(e.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var events = actors.SelectMany(a => listed[a].Ordered()).ToLookup(EventLabels.Of, v => v.Probability);
        Original = [.. EventLabels.All.Select(k => (float)events[k].DefaultIfEmpty(0).Max())];
    }

    internal int[] Actors { get; }
    internal IReadOnlyList<TaggedEntity> People { get; }
    internal HashSet<string> Forms { get; }

    internal float[] Original { get; }

    internal IReadOnlyList<LoggedAnswer> Calls => calls;

    internal bool Suspect => People.Any(e => e.Party == NewsPartyRole.Suspect);

    internal bool Has(string s) => Forms.Any(f => f.Length > 1 && s.Contains(f, StringComparison.OrdinalIgnoreCase));

    internal int First(string s) => Forms.Where(f => f.Length > 1).Select(f => s.IndexOf(f, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();

    internal static List<EventSubject> Of(EventRoster roster, IReadOnlyList<EventAnswers.ListedEvents> listed, IReadOnlyList<LoggedAnswer> answers)
    {
        var ofProfile = Enumerable.Range(0, roster.Entities.Count).ToLookup(a => roster.ProfileMode && roster.Profile[a]);
        var nodes = ofProfile[false].Select(a => new EventSubject(roster, listed, [a])).ToList();
        if (roster.ProfileMode) nodes.Insert(0, new EventSubject(roster, listed, [.. ofProfile[true]]));
        var mentions = nodes.SelectMany(a => a.Forms.Select(f => (f, a))).ToLookup(x => x.f, x => x.a, StringComparer.OrdinalIgnoreCase);
        foreach (var (call, a) in answers.SelectMany(c => mentions[c.Mention].Select(a => (c, a)))) a.calls.Add(call);
        return nodes;
    }
}
