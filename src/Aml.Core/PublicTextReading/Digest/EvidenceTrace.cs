using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Core.PublicTextReading.Digest;

internal sealed record EvidenceTrace(IReadOnlyList<TracedPerson> Persons, IReadOnlyList<TracedEvent> Events);

internal sealed record TracedPerson(int Start, int End, string PersonKey, NewsMatch Match, PersonStanding Standing);

internal sealed record TracedEvent(int Start, int End, int SentenceStart, int SentenceEnd, NewsEventType Type, NewsCertainty Certainty,
    IReadOnlyList<TracedPerson> Candidates, IReadOnlyList<TracedPerson> Owners, IReadOnlyList<TracedPerson> KeptOwners, OwnerBasis Basis, int? Survivor);

public static partial class NewsDigests
{
    internal static EvidenceTrace Trace(NewsText news, IReadOnlyList<string> profileNames)
    {
        var (owners, told, kept) = Read(news, Searched(profileNames));
        var occurrences = told.Concat(kept).SelectMany(p => p.Evidence).Distinct().OrderBy(e => e.Start).ThenBy(e => e.End).ToList();
        var rows = kept.SelectMany(p => p.Evidence, (p, e) => (Occurrence: e, Row: p)).ToLookup(k => k.Occurrence, k => k.Row);
        return new(owners.Mentions.ConvertAll(Person), occurrences.ConvertAll(Traced));

        TracedPerson Person(Mention m) => new(m.At, m.At + m.Length, m.Key, m.Match, owners.Standing(m));

        TracedEvent Traced(EventEvidence e)
        {
            var (start, end) = (e.Sentence.Start, e.Sentence.Start + e.Sentence.Text.Read.Length);
            var ofRows = e.Owners.FindAll(o => rows[e].Any(r => r.Event.Actor == owners.ShownAs(o) && r.Event.ActorMatch == o.Match));
            return new(e.Start, e.End, start, end, e.Type, e.Certainty, [.. owners.Between(start, end).Select(Person)],
                e.Owners.ConvertAll(Person), ofRows.ConvertAll(Person), e.Basis, rows[e].FirstOrDefault() is { } row ? occurrences.IndexOf(row.Evidence[0]) : null);
        }
    }
}
