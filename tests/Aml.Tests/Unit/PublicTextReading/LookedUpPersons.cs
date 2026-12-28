using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Lookups;

namespace Aml.Tests.Unit.PublicTextReading;

internal static class LookedUpPersons
{
    private static readonly DocumentSource[] Both = [DocumentSource.Judgment, DocumentSource.WebPage];

    internal static Task<PersonsFound> Find(ListedDocuments index, ReadOnlyDocuments now, int? year = null, int size = 100, LookupPosition? from = null, params DocumentSource[] sources) =>
        new PersonLookup(index, now, new ManualTimeProvider(FactDocuments.ReadAt)).FindAsync(new(["張文華"], year, sources is [] ? Both : sources, size, from), TestContext.Current.CancellationToken);

    internal static DocumentRecord Document(string id, params int[] ages) =>
        FactDocuments.Read([.. ages.Select((age, i) => FactDocuments.Person(i + 1, "張文華") with { StatedAge = age })]) with { DocumentId = DocumentId.Parse(id.PadRight(64, '0')) };

    internal static async Task<List<PersonsFound>> All(ListedDocuments index, ReadOnlyDocuments now, int size, int? year = null)
    {
        List<PersonsFound> answers = [await Find(index, now, year, size)];
        while (answers[^1].Next is { } next)
        {
            Assert.True(LookupPosition.TryParse(next.ToString(), out var from));
            answers.Add(await Find(index, now, year, size, from));
        }
        return answers;
    }
}
