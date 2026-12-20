using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal static class LabelWitnesses
{
    private const double Evidence = EventAnswers.EventThreshold;

    /// <summary>Over the label's anchored occurrences and the subject's persons: <c>Evidenced</c> when the reading's answer, the
    /// widest context answer (−1 for the label without a context head), a participant pair or the clause asked again reaches .40;
    /// <c>Paired</c> when both participant models do.</summary>
    internal static (bool Evidenced, bool Paired) Of(int k, int[] actors, RosterReading read)
    {
        var (roster, reading, context) = read;
        string h = EventLabels.All[k];
        var questions = roster.Questions;
        var cells = reading.Occurrences.Select((o, i) => (o, i)).Where(t => t.o.Label == k && t.o.Anchor >= 0 && t.o.SentenceIndex >= 0)
            .SelectMany(t => actors.Select(a => (t.o, t.i, a, proof: reading.Evidence.FirstOrDefault(p =>
                p.Site.SentenceIndex == t.o.SentenceIndex && p.Site.Anchor == t.o.Anchor && p.Site.Who == a && p.Site.Label == h)))).ToArray();
        float Wide(EventOccurrence o, int a) => k >= EarlierContext.Labels ? -1 : o.Asked[a].Select(i => questions[i])
            .Select(q => context.TryGetValue((q.Form, q.Sentence), out var v) ? v[k] : -1).DefaultIfEmpty(-1).Max();
        var paired = cells.Any(c => c.proof?.Site.Paired == true);
        var evidenced = cells.Any(c => c.o.People[c.a].Features[OccurrenceRow.Probability] >= Evidence || Wide(c.o, c.a) >= Evidence
            || c.proof?.Site.Paired == true || reading.Frames[c.i][c.a][EventFrames.Again] >= Evidence);
        return (evidenced, paired);
    }
}
