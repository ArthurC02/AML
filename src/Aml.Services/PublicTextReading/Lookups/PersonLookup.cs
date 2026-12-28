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
            answer.Add(part, await store.GetAllAsync(part, ct).ConfigureAwait(false));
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

    private sealed class Answer(PersonsSought sought, HashSet<string> keys, DateOnly today)
    {
        public List<LookedUpPerson> Persons { get; } = [];

        public int LeftOut { get; private set; }

        public bool NotRead { get; private set; }

        public LookupPosition? Next { get; private set; }

        public void Add(IReadOnlyList<DocumentId> part, IReadOnlyList<DocumentUnderJob> stored)
        {
            var read = stored.Select(s => s.Record).Where(d => d.Status == DocumentStatus.Read).ToDictionary(d => d.DocumentId);
            foreach (var document in part.Where(read.ContainsKey).Select(id => read[id]).TakeWhile(_ => Next is null))
            {
                var named = (document.Persons ?? []).Select((person, before) => (Person: person, Before: before)).Skip(sought.From?.PassedOf(document) ?? 0)
                    .Where(p => PersonKeys.Of(p.Person.UnmaskedNames()).Any(keys.Contains))
                    .ToLookup(p => StatedBirthYears.LeaveOut(new(document, p.Person), sought.BirthYear, today));
                var returned = named[false].ToList();
                var room = sought.PageSize - Persons.Count;
                Next = returned.Count > room ? LookupPosition.In(document, returned[room].Before) : null;
                LeftOut += named[true].Count(p => Next is null || p.Before < returned[room].Before);
                var facts = document with { Text = null, Persons = null, OtherEvents = null, Model = null };
                Persons.AddRange(returned.Take(room).Select(p => new LookedUpPerson(facts, p.Person)));
            }
            NotRead |= part.TakeWhile(id => id != Next?.DocumentId).Any(id => !read.ContainsKey(id));
        }
    }
}
