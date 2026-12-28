using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed record DecidedEvents(int[] Entities, HashSet<string> Labels, IReadOnlyDictionary<string, (double P, string Quote)> Admitted)
{
    internal static DecidedEvents Of(int s, int[] actors, DocumentEvidence d)
    {
        var subject = new SubjectEvidence(s, actors, d);
        var decided = Enumerable.Range(0, EventLabels.All.Count).Select(k => (K: k, P: subject.Probability(k))).Where(x => x.P.HasValue).ToList();
        var admitted = decided.Select(x => (x.K, P: (double)x.P!.Value, Quote: subject.Quote(x.K))).Where(x => x.Quote is not null)
            .ToDictionary(x => EventLabels.All[x.K], x => (x.P, x.Quote!));
        return new(actors, [.. decided.Select(x => EventLabels.All[x.K])], admitted);
    }
}
