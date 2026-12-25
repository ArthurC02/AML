using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Services.Ports;

namespace Aml.Services.PublicTextReading.Pages;

public sealed class PersonLookup(IPersonIndex index, IPageStore store, TimeProvider clock)
{
    /// <summary>Of documents read for one answer.</summary>
    public const int MaxPages = 500;

    /// <summary>Returns once the index can answer, else throws as the lookup would.</summary>
    public Task ReadyAsync(CancellationToken ct) => index.FindAsync([], [], ct);

    public async Task<PersonsFound> FindAsync(PersonsSought sought, CancellationToken ct)
    {
        var keys = PersonKeys.Of(sought.NameForms).ToHashSet(StringComparer.Ordinal);
        var found = await index.FindAsync([.. keys], sought.Sources, ct).ConfigureAwait(false);
        // By id: a document keeps its place whatever is added, removed or read again between two answers.
        var pages = found.Pages.Where(p => sought.From?.IsPast(p) != true).OrderBy(p => p.ToString(), StringComparer.Ordinal).ToList();
        var answer = new Answer(sought, keys, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        foreach (var part in pages.Take(MaxPages).Chunk(PageReceiver.PagesPerRead).TakeWhile(_ => answer.Next is null))
            answer.Add(part, await ReadAsync(part, ct).ConfigureAwait(false));
        var next = answer.Next ?? (pages.Count > MaxPages ? new LookupPosition(pages[MaxPages]) : null);
        var judgments = sought.Sources.Contains(DocumentSource.Judgment);
        (LookupIncompleteness Cause, bool Holds)[] causes =
        [
            (LookupIncompleteness.MorePages, next is not null), (LookupIncompleteness.JudgmentsNotCollected, judgments && found.Judgments is null),
            (LookupIncompleteness.IndexRowUnreadable, !found.Whole), (LookupIncompleteness.PageNotRead, answer.NotRead),
            (LookupIncompleteness.JudgmentsNotRead, judgments && found.Judgments is { NotRead: > 0 }),
        ];
        return new(answer.Persons, answer.LeftOut, [.. causes.Where(c => c.Holds).Select(c => c.Cause)], new(found.ReadAt, judgments ? found.Judgments : null), next);
    }

    private async Task<Dictionary<PageId, PageRecord>> ReadAsync(PageId[] pages, CancellationToken ct) =>
        (await store.GetAllAsync(pages, ct).ConfigureAwait(false)).Select(p => p.Page).Where(p => p.Status == PageStatus.Read).ToDictionary(p => p.PageId);

    /// <summary>Goes on past its last person to the first it has no place for, so what it counts lies before Next and no answer counts it again.</summary>
    private sealed class Answer(PersonsSought sought, HashSet<string> keys, DateOnly today)
    {
        public List<LookedUpPerson> Persons { get; } = [];

        public int LeftOut { get; private set; }

        public bool NotRead { get; private set; }

        public LookupPosition? Next { get; private set; }

        public void Add(IEnumerable<PageId> pages, Dictionary<PageId, PageRecord> read)
        {
            foreach (var page in pages.TakeWhile(_ => Next is null).Select(read.GetValueOrDefault)) Add(page);
        }

        // By the names of the reading the page holds now, not of the one that wrote its keys.
        private void Add(PageRecord? page)
        {
            NotRead |= page is null;
            var passed = page is null ? 0 : sought.From?.PassedOf(page) ?? 0;
            var persons = (page?.Persons ?? []).Select((person, before) => (Person: person, Before: before)).Skip(passed)
                .Where(p => PersonKeys.Of(p.Person.UnmaskedNames()).Any(keys.Contains));
            foreach (var (person, before) in persons.TakeWhile(_ => Next is null)) Add(page!, person, before);
        }

        private void Add(PageRecord page, PagePerson person, int before)
        {
            if (StatedBirthYears.LeaveOut(page, person, sought.BirthYear, today)) LeftOut++;
            else if (Persons.Count == sought.PageSize) Next = LookupPosition.In(page, before);
            else Persons.Add(new(page with { Text = null, Persons = null, OtherEvents = null, Model = null }, person));
        }
    }
}
