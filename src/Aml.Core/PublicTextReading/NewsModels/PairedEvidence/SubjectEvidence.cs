using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed class SubjectEvidence
{
    private const float Bar = 0.40f;

    private readonly int subject;
    private readonly int[] actors;
    private readonly DocumentEvidence document;
    private readonly HashSet<string> accepted;
    private readonly Lazy<float[]>[] readers;

    internal SubjectEvidence(int subject, int[] actors, DocumentEvidence document)
    {
        this.subject = subject;
        this.actors = actors;
        this.document = document;
        accepted = document.Core[subject].Concat(document.Reading.Evidence.Where(t => t.Supported && actors.Contains(t.Site.Who)).Select(t => t.Site.Label)).ToHashSet();
        var (bag, models) = (actors.SelectMany(a => document.Rows[a]).ToArray(), document.Models);
        Lazy<float[]> own = new(() => BagScore.Read(bag.Select(r => document.Subject.Build(r.Person, r.SentenceIndex)), models.SubjectReader));
        readers = document.Cast is not { } cast ? [own]
            : [own, new(() => BagScore.Read(bag.Select(r => cast.Build(r.Person, r.SentenceIndex)), models.CastReader))];
    }

    internal Dictionary<EventStep, ListedEvent?> Decided() =>
        Enumerable.Range(0, EventLabels.Count).Select(k => (K: k, P: Probability(k))).Where(x => x.P.HasValue)
            .ToDictionary(x => EventAnswers.Label(EventLabels.All[x.K])!.Value, x => Quote(x.K) is { } quote ? new ListedEvent(x.P!.Value, quote) : (ListedEvent?)null);

    private float? Probability(int k)
    {
        var claim = new EventClaim(new(k), actors);
        var h = claim.Label.Name;
        var standing = new LabelStanding(claim, document.Core[subject].Contains(h), accepted.Contains(h), document.Vote.Scores.GetValueOrDefault((subject, k)));
        var x = AdditionFeatures.Of(standing, document.Vote.Options[subject].Who, document.RosterReading);
        var score = x is null ? 0 : document.Models.Addition(x);
        var (evidenced, paired) = LabelWitnesses.Of(claim, document.RosterReading);
        var (own, rival) = (OwnClauseEvidence.Of(claim, document.Views), RivalClauseEvidence.Of(claim, document.Roster, document.Views));
        var settled = new EventSettlement(standing.Found, score, document.Models.AdditionBar, evidenced, paired, own, rival).Settled;
        var votes = readers.Select(r => r.Value[k]);
        if (!Lists(settled, paired, votes)) return null;
        return Highest(claim, settled ? [score] : [score, votes.First(p => p >= Bar)]);
    }

    private static bool Lists(bool settled, bool paired, IEnumerable<float> readerScores) => settled || (paired && readerScores.Any(p => p >= Bar));

    private float Highest(EventClaim claim, float[] scores)
    {
        var (k, h) = (claim.Label.Index, claim.Label.Name);
        var votes = document.Vote.Scores.TryGetValue((subject, k), out var vote) ? [vote] : Array.Empty<float>();
        var agreements = document.Reading.Evidence.Where(t => t.Site.Label == h && claim.Of(t.Site.Who) && t.Site.Paired).Select(t => t.Site.Agreement);
        var clauses = actors.SelectMany(a => document.Views[a]).Select(r => r.Prob.GetValueOrDefault(h));
        return scores.Concat(votes).Concat(agreements).Concat(clauses).Where(float.IsFinite).Append(EventAnswers.EventThresholdAsFloat).Max();
    }

    private string? Quote(int k)
    {
        string h = EventLabels.All[k];
        var roster = document.Roster;
        var site = document.Reading.Evidence.Where(t => t.Site.Label == h && actors.Contains(t.Site.Who) && t.Site.SentenceIndex >= 0)
            .OrderByDescending(t => t.Site.Agreement).Select(t => roster.Sentences[t.Site.SentenceIndex]);
        var asked = roster.Questions.Select((q, i) => (q, i)).Where(t => actors.Contains(t.q.Entity))
            .OrderByDescending(t => roster.Answers[t.i].GetValueOrDefault(h)).Select(t => t.q.Sentence);
        var rows = actors.SelectMany(a => document.Rows[a]).Select(r => roster.Sentences[r.SentenceIndex]);
        return site.Concat(asked).Concat(rows).Select(s => TextCharacters.Head(s, EventQuestions.MaxQuote)).FirstOrDefault();
    }
}
