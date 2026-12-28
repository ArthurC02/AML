using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal static class LabelWitnesses
{
    private const double Evidence = EventAnswers.EventThreshold;

    internal static (bool Evidenced, bool Paired) Of(EventClaim claim, RosterReading read)
    {
        var (roster, reading, context) = read;
        var (k, h, actors) = (claim.Label.Index, claim.Label.Name, claim.Actors);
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
