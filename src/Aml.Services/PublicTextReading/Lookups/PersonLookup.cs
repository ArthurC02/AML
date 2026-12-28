using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Services.PublicTextReading.Lookups;

public sealed class PersonLookup(IPersonIndex index, IDocumentStore store, TimeProvider clock)
{
    public const int MaxDocuments = 500;

    public Task ReadyAsync(CancellationToken ct) => index.FindAsync([], [], ct);

    public async Task<PersonsFound> FindAsync(PersonsSought sought, CancellationToken ct)
    {
        var keys = PersonKeys.Of(sought.NameForms).ToHashSet(StringComparer.Ordinal);
        var found = await index.FindAsync([.. keys], sought.Sources, ct).ConfigureAwait(false);
        var documents = found.Documents.Where(p => sought.From?.IsPast(p) != true).OrderBy(p => p.ToString(), StringComparer.Ordinal).ToList();
        var answer = new Answer(sought, keys, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        foreach (var part in documents.Take(MaxDocuments).Chunk(DocumentReceiver.DocumentsPerRead).TakeWhile(_ => answer.Next is null))
            answer.Add(part, await ReadAsync(part, ct).ConfigureAwait(false));
        var next = answer.Next ?? (documents.Count > MaxDocuments ? new LookupPosition(documents[MaxDocuments]) : null);
        var judgments = sought.Sources.Contains(DocumentSource.Judgment);
        (LookupIncompleteness Cause, bool Holds)[] causes =
        [
            (LookupIncompleteness.MorePages, next is not null), (LookupIncompleteness.JudgmentsNotCollected, judgments && found.Judgments is null),
            (LookupIncompleteness.IndexRowUnreadable, !found.Whole), (LookupIncompleteness.DocumentNotRead, answer.NotRead),
            (LookupIncompleteness.JudgmentsNotRead, judgments && found.Judgments is { NotRead: > 0 }),
        ];
        return new(answer.Persons, answer.LeftOut, [.. causes.Where(c => c.Holds).Select(c => c.Cause)], new(found.ReadAt, judgments ? found.Judgments : null), next);
    }

    private async Task<Dictionary<DocumentId, DocumentRecord>> ReadAsync(DocumentId[] documents, CancellationToken ct) =>
        (await store.GetAllAsync(documents, ct).ConfigureAwait(false)).Select(p => p.Record).Where(p => p.Status == DocumentStatus.Read).ToDictionary(p => p.DocumentId);

    private sealed class Answer(PersonsSought sought, HashSet<string> keys, DateOnly today)
    {
        public List<LookedUpPerson> Persons { get; } = [];

        public int LeftOut { get; private set; }

        public bool NotRead { get; private set; }

        public LookupPosition? Next { get; private set; }

        public void Add(IEnumerable<DocumentId> documents, Dictionary<DocumentId, DocumentRecord> read)
        {
            foreach (var document in documents.TakeWhile(_ => Next is null).Select(id => read.GetValueOrDefault(id))) Add(document);
        }

        private void Add(DocumentRecord? document)
        {
            NotRead |= document is null;
            var passed = document is null ? 0 : sought.From?.PassedOf(document) ?? 0;
            var persons = (document?.Persons ?? []).Select((person, before) => (Person: person, Before: before)).Skip(passed)
                .Where(p => PersonKeys.Of(p.Person.UnmaskedNames()).Any(keys.Contains));
            foreach (var (person, before) in persons.TakeWhile(_ => Next is null)) Add(document!, person, before);
        }

        private void Add(DocumentRecord document, DocumentPerson person, int before)
        {
            if (StatedBirthYears.LeaveOut(new(document, person), sought.BirthYear, today)) LeftOut++;
            else if (Persons.Count == sought.PageSize) Next = LookupPosition.In(document, before);
            else Persons.Add(new(document with { Text = null, Persons = null, OtherEvents = null, Model = null }, person));
        }
    }
}
