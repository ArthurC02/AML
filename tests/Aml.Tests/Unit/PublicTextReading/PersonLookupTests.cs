using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Lookups;
using static Aml.Tests.Unit.PublicTextReading.LookedUpPersons;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PersonLookup))]
public class PersonLookupTests
{
    private const string Far = "被告張文華（1950年3月1日生）遭起訴。", Near = "被告張文華（1980年3月1日生）遭起訴。";

    private static string Url(int n) => $"https://news.example.test/{n}";

    private static Task<PersonsFound> FindIn(DocumentRecord[] written, ReadOnlyDocuments now, int? year = 1980) => Find(new ListedDocuments(written), now, year);

    [Fact]
    public async Task The_persons_come_with_their_document_and_without_its_text_and_other_persons_and_the_rest_are_counted()
    {
        DocumentRecord[] documents = [DocumentLookups.Of(Far, url: Url(1)), DocumentLookups.Of(Near + "證人林雅婷到庭。", url: Url(2))];

        var found = await FindIn(documents, new(documents));

        var person = Assert.Single(found.Persons);
        Assert.Equal((1, 0, null), (found.LeftOut, found.Incomplete.Count, found.Next));
        Assert.Equal(documents[1] with { Text = null, Persons = null, OtherEvents = null }, person.Document);
        Assert.Equal(DocumentLookups.Person(documents[1], "張文華"), person.Person);
    }

    [Fact]
    public async Task Without_a_birth_year_nobody_is_left_out()
    {
        var document = DocumentLookups.Of(Far);

        var found = await FindIn([document], new(document), year: null);

        Assert.Equal((1, 0), (found.Persons.Count, found.LeftOut));
    }

    [Theory]
    [InlineData(Far, 0, 1)]
    [InlineData(Near, 1, 0)]
    [InlineData("證人林雅婷到庭。", 0, 0)]
    public async Task A_person_is_judged_on_the_page_as_it_is_now(string now, int returned, int leftOut)
    {
        var found = await FindIn([DocumentLookups.Of(Near + "證人林雅婷到庭。")], new(DocumentLookups.Of(now)));

        Assert.Equal((returned, leftOut, 0), (found.Persons.Count, found.LeftOut, found.Incomplete.Count));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(100)]
    public async Task Who_is_left_out_and_what_was_not_read_is_told_by_one_answer_only(int size)
    {
        DocumentRecord[] documents = [.. Enumerable.Range(1, 30).Select(n => DocumentLookups.Of(n % 2 == 0 ? Near : Far, url: Url(n))), DocumentLookups.Of(Near, url: Url(31)) with { Status = DocumentStatus.Pending }];

        var answers = await All(new(documents), new(documents), size, 1980);

        Assert.Equal((15, 15, 1), (answers.Sum(a => a.Persons.Count), answers.Sum(a => a.LeftOut), answers.Count(a => a.Incomplete.Contains(LookupIncompleteness.DocumentNotRead))));
        Assert.All(answers.SkipLast(1), a => Assert.Equal(size, a.Persons.Count));
        Assert.Equal(15, answers.SelectMany(a => a.Persons).Select(p => p.Document.DocumentId).Distinct().Count());
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(false, 0, true, LookupIncompleteness.IndexRowUnreadable)]
    [InlineData(true, null, true, LookupIncompleteness.JudgmentsNotCollected)]
    [InlineData(true, 1, true, LookupIncompleteness.JudgmentsNotRead)]
    [InlineData(true, null, false)]
    [InlineData(true, 1, false)]
    public async Task An_answer_from_an_index_not_whole_or_without_the_judgments_asked_for_is_marked(bool whole, int? notRead, bool judgments, params LookupIncompleteness[] incomplete)
    {
        var coverage = notRead is { } count ? DocumentLookups.Collected with { NotRead = count } : null;

        var found = await Find(new ListedDocuments { Whole = whole, Judgments = coverage }, new ReadOnlyDocuments(), sources: judgments ? [DocumentSource.Judgment] : [DocumentSource.WebPage]);

        Assert.Empty(found.Persons);
        Assert.Equal(incomplete, found.Incomplete);
        Assert.Equal(new(ListedDocuments.IndexReadAt, judgments ? coverage : null), found.Coverage);
    }

    [Theory]
    [InlineData(1, DocumentSource.Judgment)]
    [InlineData(1, DocumentSource.WebPage)]
    [InlineData(2, DocumentSource.Judgment, DocumentSource.WebPage)]
    public async Task Only_documents_of_the_sources_asked_for_are_read(int read, params DocumentSource[] sources)
    {
        DocumentRecord[] documents = [DocumentLookups.Of(Near), DocumentLookups.Judgment(Near)];
        var now = new ReadOnlyDocuments(documents);

        var found = await Find(new ListedDocuments(documents), now, sources: sources);

        Assert.Equal(sources.Order(), found.Persons.Select(p => p.Document.Source).Order());
        Assert.Equal(read, now.Asked.Sum(a => a.Count));
    }

    [Theory]
    [InlineData(DocumentStatus.Read)]
    [InlineData(DocumentStatus.Pending, LookupIncompleteness.DocumentNotRead)]
    [InlineData(null, LookupIncompleteness.DocumentNotRead)]
    public async Task A_document_that_holds_no_reading_now_is_marked(DocumentStatus? now, params LookupIncompleteness[] incomplete)
    {
        DocumentRecord[] documents = [DocumentLookups.Of(Near, url: Url(1)), DocumentLookups.Of(Near, url: Url(2))];

        var found = await FindIn(documents, now is { } status ? new(documents[0], documents[1] with { Status = status }) : new(documents[0]));

        Assert.Equal(now == DocumentStatus.Read ? 2 : 1, found.Persons.Count);
        Assert.Equal(incomplete, found.Incomplete);
    }

    [Theory]
    [InlineData(null, LookupIncompleteness.MorePages, LookupIncompleteness.JudgmentsNotCollected, LookupIncompleteness.IndexRowUnreadable, LookupIncompleteness.DocumentNotRead)]
    [InlineData(2, LookupIncompleteness.MorePages, LookupIncompleteness.IndexRowUnreadable, LookupIncompleteness.DocumentNotRead, LookupIncompleteness.JudgmentsNotRead)]
    public async Task Every_cause_that_holds_is_named_once_in_a_fixed_order(int? notRead, params LookupIncompleteness[] incomplete)
    {
        DocumentRecord[] documents = [Document("a", 31), Document("b", 32), Document("c", 33), Document("d", 34)];
        var coverage = notRead is { } count ? DocumentLookups.Collected with { NotRead = count } : null;

        var found = await Find(new ListedDocuments(documents) { Whole = false, Judgments = coverage }, new([.. documents.Take(2).Select(p => p with { Status = DocumentStatus.Pending }), .. documents.Skip(2)]), size: 1);

        Assert.Equal(incomplete, found.Incomplete);
    }
}
