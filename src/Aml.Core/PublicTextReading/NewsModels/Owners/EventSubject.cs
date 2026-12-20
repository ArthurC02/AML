using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

/// <summary>An entity as the reading gave it, with what the owners read of it; the reading's own entity type comes later in the
/// namespace order.</summary>
internal sealed record OwnerEntity(string Name, IReadOnlyList<string> OtherForms, bool Organisation, NewsParty? Party, bool ProfileName, int Mentions,
    IReadOnlyList<NewsModelEvent> Events);

/// <summary>The persons decided as one: with Profile names all the Profile's entities together, else each entity alone
/// (watchlist-and-adverse-information.md#owners).</summary>
internal sealed class EventSubject
{
    private readonly List<LoggedAnswer> calls = [];

    private EventSubject(IReadOnlyList<OwnerEntity> people)
    {
        People = people;
        Forms = people.SelectMany(e => e.OtherForms.Prepend(e.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Original = [.. EventLabels.All.Select(k => (float)people.SelectMany(e => e.Events).Where(v => EventLabels.Of(v) == k).Select(v => v.Probability).DefaultIfEmpty(0).Max())];
    }

    internal IReadOnlyList<OwnerEntity> People { get; }
    internal HashSet<string> Forms { get; }

    /// <summary>Per label the highest probability the reading listed for these persons, 0 when none.</summary>
    internal float[] Original { get; }

    /// <summary>The logged answers asked of one of the subject's forms, in the order asked.</summary>
    internal IReadOnlyList<LoggedAnswer> Calls => calls;

    internal bool Suspect => People.Any(e => e.Party == NewsParty.Suspect);

    internal bool Has(string s) => Forms.Any(f => f.Length > 1 && s.Contains(f, StringComparison.OrdinalIgnoreCase));

    internal int First(string s) => Forms.Where(f => f.Length > 1).Select(f => s.IndexOf(f, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();

    /// <summary>With Profile names the Profile's subject first (possibly with no entity), then every other entity alone.</summary>
    internal static List<EventSubject> Of(IReadOnlyList<OwnerEntity> entities, bool profileMode, IReadOnlyList<LoggedAnswer> answers)
    {
        var nodes = entities.Where(e => !profileMode || !e.ProfileName).Select(e => new EventSubject([e])).ToList();
        if (profileMode) nodes.Insert(0, new EventSubject([.. entities.Where(e => e.ProfileName)]));
        var mentions = nodes.SelectMany(a => a.Forms.Select(f => (f, a))).ToLookup(x => x.f, x => x.a, StringComparer.OrdinalIgnoreCase);
        foreach (var (call, a) in answers.SelectMany(c => mentions[c.Mention].Select(a => (c, a)))) a.calls.Add(call);
        return nodes;
    }
}
