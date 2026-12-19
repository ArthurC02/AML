using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

/// <summary>One subject's decided labels, and for each the probability and quote it is listed with when no entity of the subject
/// lists it yet (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed record DecidedEvents(int[] Entities, HashSet<string> Labels, IReadOnlyDictionary<string, (double P, string Quote)> Admitted)
{
    /// <summary>Throws <see cref="InvalidDataException"/> when a model or an input does not have the expected shape.</summary>
    internal static DecidedEvents Of(int s, int[] actors, DocumentEvidence d, bool auto)
    {
        var who = d.Options[s].Who;
        var accepted = d.Core[s].Concat(actors.SelectMany(a => d.Supported[a])).ToHashSet();
        var bag = actors.SelectMany(a => d.Rows[a]).ToArray();
        var subject = new Lazy<float[]>(() => BagScore.Read(bag.Select(r => ((int[], int)?)d.Subject.Build(r.Person, r.SentenceIndex)), d.Models.SubjectReader)
            ?? throw new InvalidDataException("The subject reader's bag has an unexpected shape"));
        var cast = new Lazy<float[]>(() => (d.Cast is null ? null : BagScore.Read(bag.Select(r => d.Cast.Build(r.Person, r.SentenceIndex)), d.Models.CastReader))
            ?? throw new InvalidDataException("The cast reader's bag has an unexpected shape"));
        var decided = Enumerable.Range(0, EventLabels.All.Count).Select(k => Decide(k, s, actors, who, accepted, d, auto, subject, cast))
            .Where(x => x.Listed).ToList();
        var admitted = decided.Select(x => (x.K, x.P, Quote: Quote(x.K, actors, d))).Where(x => x.Quote is not null)
            .ToDictionary(x => EventLabels.All[x.K], x => (x.P, x.Quote!));
        return new(actors, [.. decided.Select(x => EventLabels.All[x.K])], admitted);
    }

    private static (int K, bool Listed, double P) Decide(int k, int s, int[] actors, EventSubject who, HashSet<string> accepted, DocumentEvidence d, bool auto,
        Lazy<float[]> subject, Lazy<float[]> cast)
    {
        string h = EventLabels.All[k];
        var found = accepted.Contains(h);
        var verifier = d.Vote.Scores.GetValueOrDefault((s, k));
        var x = AdditionFeatures.Of(k, actors, who, d.Roster, d.Reading, d.Context, d.Core[s].Contains(h), found, verifier, auto);
        var score = x is null ? 0 : d.Models.Addition(x);
        var (evidenced, paired) = LabelWitnesses.Of(k, actors, d.Roster, d.Reading, d.Context);
        var rival = RivalClauseEvidence.Of(k, actors, d.Roster.Sentences, d.Roster.Entities, d.Roster.Questions, d.Roster.Answers, d.Views)
            ?? throw new InvalidDataException("The clause evidence has an unexpected shape");
        var settled = new EventSettlement(found, score, d.Models.AdditionBar, evidenced, paired, OwnClauseEvidence.Of(k, actors, d.Views), rival).Settled;
        var listed = PairedEvidenceRule.Lists(settled, paired, () => subject.Value[k], () => cast.Value[k]);
        if (!listed) return (k, false, 0);
        // The readers' scores are read only where the rule asked them, so reading them here asks nothing again.
        float[] readers = settled ? [] : subject.Value[k] >= PairedEvidenceRule.Bar ? [subject.Value[k]] : [cast.Value[k]];
        var scores = d.Vote.Scores.TryGetValue((s, k), out var vote) ? [vote, score] : new[] { score };
        var agreements = d.Reading.Evidence.Where(t => t.Site.Label == h && actors.Contains(t.Site.Who) && t.Site.Paired).Select(t => t.Site.Agreement);
        var clauses = actors.SelectMany(a => d.Views[a]).Select(r => r.Prob.GetValueOrDefault(h));
        // Never under the listing threshold, which is not a measured probability (watchlist-and-adverse-information.md#decision).
        var p = scores.Concat(agreements).Concat(clauses).Concat(readers).Where(float.IsFinite).Append(EventAnswers.EventThresholdAsFloat).Max();
        return (k, true, p);
    }

    /// <summary>A sentence of the text for an added label: the subject's strongest participant evidence for it, else the subject's
    /// question with the highest answer for it, else the subject's first evidence sentence.</summary>
    private static string? Quote(int k, int[] actors, DocumentEvidence d)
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
