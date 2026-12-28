using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed class SubjectEvidence
{
    private readonly int s;
    private readonly int[] actors;
    private readonly DocumentEvidence d;
    private readonly HashSet<string> accepted;
    private readonly Lazy<float[]> subject, cast;

    internal SubjectEvidence(int s, int[] actors, DocumentEvidence d)
    {
        this.s = s;
        this.actors = actors;
        this.d = d;
        accepted = d.Core[s].Concat(actors.SelectMany(a => d.Supported[a])).ToHashSet();
        var bag = actors.SelectMany(a => d.Rows[a]).ToArray();
        subject = new(() => BagScore.Read(bag.Select(r => ((int[], int)?)d.Subject.Build(r.Person, r.SentenceIndex)), d.Models.SubjectReader)
            ?? throw new InvalidDataException("The subject reader's bag has an unexpected shape"));
        cast = new(() => (d.Cast is null ? null : BagScore.Read(bag.Select(r => d.Cast.Build(r.Person, r.SentenceIndex)), d.Models.CastReader))
            ?? throw new InvalidDataException("The cast reader's bag has an unexpected shape"));
    }

    internal float? Probability(int k)
    {
        var claim = new EventClaim(new(k), actors);
        var h = claim.Label.Name;
        var standing = new LabelStanding(claim, d.Core[s].Contains(h), accepted.Contains(h), d.Vote.Scores.GetValueOrDefault((s, k)));
        var x = AdditionFeatures.Of(standing, d.Vote.Options[s].Who, d.RosterReading);
        var score = x is null ? 0 : d.Models.Addition(x);
        var (evidenced, paired) = LabelWitnesses.Of(claim, d.RosterReading);
        var rival = RivalClauseEvidence.Of(claim, d.Roster, d.Views) ?? throw new InvalidDataException("The clause evidence has an unexpected shape");
        var settled = new EventSettlement(standing.Found, score, d.Models.AdditionBar, evidenced, paired, OwnClauseEvidence.Of(claim, d.Views), rival).Settled;
        var readers = new[] { subject, cast }.Select(r => r.Value[k]);
        if (!PairedEvidenceRule.Lists(settled, paired, readers)) return null;
        return Highest(claim, settled ? [score] : [score, readers.First(p => p >= PairedEvidenceRule.Bar)]);
    }

    private float Highest(EventClaim claim, float[] scores)
    {
        var (k, h) = (claim.Label.Index, claim.Label.Name);
        var votes = d.Vote.Scores.TryGetValue((s, k), out var vote) ? [vote] : Array.Empty<float>();
        var agreements = d.Reading.Evidence.Where(t => t.Site.Label == h && claim.Of(t.Site.Who) && t.Site.Paired).Select(t => t.Site.Agreement);
        var clauses = actors.SelectMany(a => d.Views[a]).Select(r => r.Prob.GetValueOrDefault(h));
        return scores.Concat(votes).Concat(agreements).Concat(clauses).Where(float.IsFinite).Append(EventAnswers.EventThresholdAsFloat).Max();
    }

    internal string? Quote(int k)
    {
        string h = EventLabels.All[k];
        var roster = d.Roster;
        var site = d.Reading.Evidence.Where(t => t.Site.Label == h && actors.Contains(t.Site.Who) && t.Site.SentenceIndex >= 0)
            .OrderByDescending(t => t.Site.Agreement).Select(t => roster.Sentences[t.Site.SentenceIndex]);
        var asked = roster.Questions.Select((q, i) => (q, i)).Where(t => actors.Contains(t.q.Entity))
            .OrderByDescending(t => roster.Answers[t.i].GetValueOrDefault(h)).Select(t => t.q.Sentence);
        var rows = actors.SelectMany(a => d.Rows[a]).Select(r => roster.Sentences[r.SentenceIndex]);
        return site.Concat(asked).Concat(rows).Select(EventAnswers.Quote).FirstOrDefault();
    }
}
