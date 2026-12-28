using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed class PairedEvidenceReading(EventRoster roster, IReadOnlyList<LoggedAnswer> answers, PairedModels models)
{
    private static readonly Dictionary<(NewsEventType, NewsCertainty), string> Heads =
        EventLabels.All.ToDictionary(h => EventAnswers.Label(h)!.Value, h => h);

    internal bool Revise(List<EventAnswers.ListedEvents> best)
    {
        var owners = roster.Entities.Select((e, i) => new OwnerEntity(e.Name, [.. e.Forms.Where(f => f != e.Name)], IsOrganisation(e.Role), Party(e.Role),
            roster.Profile[i], e.Mentions, best[i].Ordered())).ToList();
        var decided = Decide(owners);
        foreach (var d in decided ?? []) Settle(best, d);
        return decided is not null;
    }

    private List<DecidedEvents>? Decide(List<OwnerEntity> owners)
    {
        var d = Guarded(() => Document(owners));
        if (d is null) return null;
        int Index(OwnerEntity e) => Enumerable.Range(0, owners.Count).First(i => ReferenceEquals(owners[i], e));
        var subjects = d.Vote.Options.Select((o, s) => (s, o.Target, Actors: o.Who.People.Select(Index).ToArray()))
            .Where(t => (t.Target || !roster.ProfileMode) && t.Actors.Length > 0).ToList();
        if (subjects.Any(t => t.Actors.Sum(a => d.Rows[a].Count()) > models.Bounds.BagInputs)) return null;
        return [.. subjects.Select(t => Guarded(() => DecidedEvents.Of(t.s, t.Actors, d))).OfType<DecidedEvents>()];
    }

    private DocumentEvidence? Document(List<OwnerEntity> owners)
    {
        var evidence = models.Evidence;
        if (evidence.Tokens(roster.Text).Count > models.Bounds.Tokens) return null;
        if (OwnerVote.Of(OwnerFeatures.Of(roster, owners, answers), evidence) is not { } vote) return null;
        if (SharedListEvents.Of(roster.Text, vote, models) is not { } core) return null;
        if (ParticipantReading.Read(roster, models) is not { } reading) return null;
        if (EarlierContext.Read(roster.Sentences, roster.Questions, evidence) is not { } context) return null;
        if (EvidenceSentences.Of(roster, context) is not { } rows) return null;
        if (ClauseWindows.Read(roster, models.Events) is not { } views) return null;
        var marks = new SentenceMarks(roster.Sentences, roster.Entities, evidence);
        var codes = PersonCodes.Of(roster.Tagged, roster.Entities);
        return new(roster, evidence, vote, core, reading, SupportedEvents.Of(reading.Evidence, roster.Entities.Count), context, rows.ToLookup(t => t.Person),
            views, new SubjectMarkedInput(marks, evidence), codes is null ? null : new CastMarkedInput(marks, codes, evidence));
    }

    private static T? Guarded<T>(Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static void Settle(List<EventAnswers.ListedEvents> best, DecidedEvents d)
    {
        var dropped = d.Entities.SelectMany(e => best[e].Keys.Where(key => Heads.TryGetValue(key, out var h) && !d.Labels.Contains(h)).Select(key => (e, key))).ToList();
        foreach (var (e, key) in dropped) best[e].Remove(key);
        var added = d.Admitted.Where(t => !d.Entities.Any(e => best[e].TryGet(EventAnswers.Label(t.Key)!.Value, out _))).ToList();
        foreach (var (label, (p, quote)) in added) best[d.Entities[0]].Add(EventAnswers.Label(label)!.Value, p, quote);
    }
}
