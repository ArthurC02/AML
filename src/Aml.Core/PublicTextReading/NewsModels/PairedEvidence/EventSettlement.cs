using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

/// <summary>Whether a label is settled for a subject without the cross-sentence readers: found by the owners or the participants, or
/// scored by the addition model over evidence; unless the subject's clauses give it to another person or contradict it
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal sealed record EventSettlement(bool Found, float Score, float AdditionBar, bool Evidenced, bool Paired, OwnClauseEvidence Own, RivalClauseEvidence Rival)
{
    internal const float Low = .40f, High = .80f;
    internal const double Evidence = .40;
    private const int ContextLabels = 25;

    internal bool Admitted => Found || (Score >= AdditionBar && Evidenced);

    internal bool Exclusive => Rival.ReadForAnother && !Rival.Matched && !Paired && !Own.Alone;

    internal bool Qualifier => Rival.Contrary && Score < High && !Paired;

    internal bool Gate => ((Exclusive && Score < Low) || Qualifier) && !Own.Alone;

    internal bool Settled => (Admitted && !Gate) || Own.StatedTwiceAlone;

    /// <summary>Over the label's anchored occurrences and the subject's persons: <c>Evidenced</c> when the reading's answer, the
    /// widest context answer (−1 for the label without a context head), a participant pair or the clause asked again reaches .40;
    /// <c>Paired</c> when both participant models do.</summary>
    internal static (bool Evidenced, bool Paired) Witnessed(int k, int[] actors, EventRoster roster, ParticipantReading reading,
        IReadOnlyDictionary<(string Form, string Sentence), float[]> context)
    {
        string h = EventLabels.All[k];
        var questions = roster.Questions;
        var cells = reading.Occurrences.Select((o, i) => (o, i)).Where(t => t.o.Label == k && t.o.Anchor >= 0 && t.o.SentenceIndex >= 0)
            .SelectMany(t => actors.Select(a => (t.o, t.i, a, proof: reading.Evidence.FirstOrDefault(p =>
                p.Site.SentenceIndex == t.o.SentenceIndex && p.Site.Anchor == t.o.Anchor && p.Site.Who == a && p.Site.Label == h)))).ToArray();
        float Wide(EventOccurrence o, int a) => k >= ContextLabels ? -1 : o.Asked[a].Select(i => questions[i])
            .Select(q => context.TryGetValue((q.Form, q.Sentence), out var v) ? v[k] : -1).DefaultIfEmpty(-1).Max();
        var paired = cells.Any(c => c.proof?.Site.Paired == true);
        var evidenced = cells.Any(c => c.o.People[c.a].Features[OccurrenceRow.Probability] >= Evidence || Wide(c.o, c.a) >= Evidence
            || c.proof?.Site.Paired == true || reading.Frames[c.i][c.a][EventFrames.Again] >= Evidence);
        return (evidenced, paired);
    }
}
