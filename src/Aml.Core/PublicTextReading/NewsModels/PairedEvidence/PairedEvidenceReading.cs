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

internal sealed class PairedEvidenceReading(EventRoster roster, IReadOnlyList<LoggedAnswer> answers, INewsModel model)
{
    private static readonly HashSet<(NewsEventType, NewsCertainty)> ModelSteps = [.. EventLabels.All.Select(h => EventAnswers.Label(h)!.Value)];

    internal DocumentEvidence Evidence(List<EventAnswers.ListedEvents> best)
    {
        var evidence = model.EventEvidence!;
        EvidenceBounds.Require(evidence.Tokens(roster.Text).Count, EvidenceBounds.MaxTokens);
        var owners = roster.Entities.Select((e, i) => new OwnerEntity(e.Name, [.. e.Forms.Where(f => f != e.Name)], IsOrganisation(e.Role), Party(e.Role),
            roster.Profile[i], e.Mentions, best[i].Ordered())).ToList();
        var vote = OwnerVote.Of(OwnerFeatures.Of(roster, owners, answers), evidence);
        var core = SharedListEvents.Of(roster, vote, model);
        var reading = ParticipantReading.Read(roster, model);
        var context = EarlierContext.Read(roster.Sentences, roster.Questions, evidence);
        var rows = EvidenceSentences.Of(roster, context).ToLookup(t => t.Person);
        var views = ClauseWindows.Read(roster, model);
        var subjects = vote.Options.Select((o, s) => (Index: s, Actors: o.Who.People.Select(p => owners.FindIndex(e => ReferenceEquals(e, p))).ToArray()))
            .Where(s => (vote.Options[s.Index].Target || !roster.ProfileMode) && s.Actors.Length > 0).ToList();
        EvidenceBounds.Require(subjects.Select(s => s.Actors.Sum(a => rows[a].Count())).DefaultIfEmpty().Max(), EvidenceBounds.MaxBagInputs);
        var marks = new SentenceMarks(roster.Sentences, roster.Entities, evidence);
        var codes = PersonCodes.Of(roster.Tagged, roster.Entities);
        return new(roster, evidence, vote, core, reading, SupportedEvents.Of(reading.Evidence, roster.Entities.Count), context, rows,
            views, new SubjectMarkedInput(marks, evidence), codes is null ? null : new CastMarkedInput(marks, codes, evidence), subjects);
    }

    internal static void Settle(List<EventAnswers.ListedEvents> best, int[] actors, Dictionary<(NewsEventType, NewsCertainty), (double P, string? Quote)> decided)
    {
        var dropped = actors.SelectMany(a => best[a].Keys.Where(step => ModelSteps.Contains(step) && !decided.ContainsKey(step)).Select(step => (a, step))).ToList();
        foreach (var (a, step) in dropped) best[a].Remove(step);
        var added = decided.Where(t => t.Value.Quote is not null && !actors.Any(a => best[a].TryGet(t.Key, out _))).ToList();
        foreach (var (step, (p, quote)) in added) best[actors[0]].Add(step, p, quote!);
    }
}
