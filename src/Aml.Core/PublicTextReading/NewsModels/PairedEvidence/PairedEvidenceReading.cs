using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

/// <summary>What the paired evidence reads of one document once, shared by every subject.</summary>
internal sealed record DocumentEvidence(EventRoster Roster, IEventEvidenceModels Models, SubjectOptions[] Options, OwnerVote Vote, HashSet<string>[] Core,
    ParticipantReading Reading, HashSet<string>[] Supported, IReadOnlyDictionary<(string Form, string Sentence), float[]> Context, ILookup<int, (int A, int J)> Rows,
    ILookup<int, ClauseReading> Views, SubjectMarkedInput Subject, CastMarkedInput? Cast);

/// <summary>The opt-in decision of each subject's events over the reading's listed ones (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class PairedEvidenceReading
{
    private static readonly Dictionary<(NewsEventType, NewsCertainty), string> Heads =
        EventLabels.All.ToDictionary(h => EventAnswers.Label(h)!.Value, h => h);

    /// <summary>Replaces the listed events of each decided subject by its decided ones, a subject that cannot be decided keeping what
    /// was listed; false, changing nothing, when the document cannot be read.</summary>
    internal static bool Revise(List<EventAnswers.ListedEvents> best, EventRoster roster, IReadOnlyList<LoggedAnswer> answers, IReadOnlyList<string> tagged,
        bool profileMode, INewsModel model, IEventEvidenceModels models, EvidenceBounds bounds)
    {
        var owners = roster.Entities.Select((e, i) => new OwnerEntity(e.Name, [.. e.Forms.Where(f => f != e.Name)], IsOrganisation(e.Role), Party(e.Role),
            roster.Profile[i], e.Mentions, best[i].Ordered())).ToList();
        var decided = Decide(roster, owners, answers, tagged, profileMode, model, models, bounds);
        foreach (var d in decided ?? []) Settle(best, d);
        return decided is not null;
    }

    /// <summary>Each subject decided once; a subject that cannot be decided is left out. Null for the whole document when a shared
    /// input does not have the expected shape or passes a bound.</summary>
    internal static List<DecidedEvents>? Decide(EventRoster roster, IReadOnlyList<OwnerEntity> owners, IReadOnlyList<LoggedAnswer> answers, IReadOnlyList<string> tagged,
        bool profileMode, INewsModel model, IEventEvidenceModels models, EvidenceBounds bounds)
    {
        var d = Guarded(() => Document(roster, owners, answers, tagged, profileMode, model, models, bounds));
        if (d is null) return null;
        // By reference: two entities read alike are still two.
        int Index(OwnerEntity e) => Enumerable.Range(0, owners.Count).First(i => ReferenceEquals(owners[i], e));
        var subjects = d.Options.Select((o, s) => (s, o.Target, Actors: o.Who.People.Select(Index).ToArray()))
            .Where(t => (t.Target || !profileMode) && t.Actors.Length > 0).ToList();
        if (subjects.Any(t => t.Actors.Sum(a => d.Rows[a].Count()) > bounds.BagInputs)) return null;
        return [.. subjects.Select(t => Guarded(() => DecidedEvents.Of(t.s, t.Actors, d, !profileMode))).OfType<DecidedEvents>()];
    }

    private static DocumentEvidence? Document(EventRoster roster, IReadOnlyList<OwnerEntity> owners, IReadOnlyList<LoggedAnswer> answers, IReadOnlyList<string> tagged,
        bool profileMode, INewsModel model, IEventEvidenceModels models, EvidenceBounds bounds)
    {
        var fits = model.EventInputFits!;
        if (models.Tokens(roster.Text).Count > bounds.Tokens) return null;
        var options = OwnerFeatures.Of(roster.Text, owners, profileMode, answers, roster.TableRows);
        var vote = OwnerVote.Of(options, models);
        var core = vote is null ? null : SharedListEvents.Of(roster.Text, options, vote, model, fits, bounds.ScopeQuestions);
        var reading = core is null ? null : ParticipantReading.Read(roster, model, models, fits, bounds.OccurrenceRows);
        var context = reading is null ? null : EarlierContext.Read(roster.Sentences, roster.Questions, models);
        var rows = context is null ? null : EvidenceSentences.Of(roster.Sentences, roster.Entities, roster.Questions, roster.Answers, context);
        var views = rows is null ? null : ClauseWindows.Read(roster.Text, roster.Sentences, roster.Entities, model, fits);
        if (views is null) return null;
        var marks = new SentenceMarks(roster.Sentences, roster.Entities, models);
        var codes = PersonCodes.Of(tagged, roster.Entities);
        return new(roster, models, options, vote!, core!, reading!, SupportedEvents.Of(reading!.Evidence, roster.Entities.Count), context!, rows!.ToLookup(t => t.A),
            views, new SubjectMarkedInput(marks, models), codes is null ? null : new CastMarkedInput(marks, codes, models));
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

    // A listed head the subject did not decide is removed from each of its entities; a decided one none of them lists goes to the first.
    private static void Settle(List<EventAnswers.ListedEvents> best, DecidedEvents d)
    {
        var dropped = d.Entities.SelectMany(e => best[e].Keys.Where(key => Heads.TryGetValue(key, out var h) && !d.Labels.Contains(h)).Select(key => (e, key))).ToList();
        foreach (var (e, key) in dropped) best[e].Remove(key);
        var added = d.Admitted.Where(t => !d.Entities.Any(e => best[e].TryGet(EventAnswers.Label(t.Key)!.Value, out _))).ToList();
        foreach (var (label, (p, quote)) in added) best[d.Entities[0]].Add(EventAnswers.Label(label)!.Value, p, quote);
    }
}
