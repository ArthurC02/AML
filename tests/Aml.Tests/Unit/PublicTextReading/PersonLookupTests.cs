using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Lookups;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PersonLookup), typeof(LookupPosition))]
public class PersonLookupTests
{
    private const string Far = "被告張文華（1950年3月1日生）遭起訴。", Near = "被告張文華（1980年3月1日生）遭起訴。";
    private static readonly DocumentSource[] Both = [DocumentSource.Judgment, DocumentSource.WebPage];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(int n) => $"https://news.example.test/{n}";

    private static Task<PersonsFound> Find(ListedDocuments index, ReadOnlyDocuments now, int? year = null, int size = 100, LookupPosition? from = null, params DocumentSource[] sources) =>
        new PersonLookup(index, now, new ManualTimeProvider(FactDocuments.ReadAt)).FindAsync(new(["張文華"], year, sources is [] ? Both : sources, size, from), Ct);

    private static Task<PersonsFound> Find(DocumentRecord[] written, ReadOnlyDocuments now, int? year = 1980) => Find(new ListedDocuments(written), now, year);

    private static DocumentRecord Document(string id, params int[] ages) =>
        FactDocuments.Read([.. ages.Select((age, i) => FactDocuments.Person(i + 1, "張文華") with { StatedAge = age })]) with { DocumentId = DocumentId.Parse(id.PadRight(64, '0')) };

    private static IEnumerable<int?> Ages(PersonsFound found) => found.Persons.Select(p => p.Person.StatedAge);

    private static async Task<List<PersonsFound>> All(ListedDocuments index, ReadOnlyDocuments now, int size, int? year = null)
    {
        List<PersonsFound> answers = [await Find(index, now, year, size)];
        while (answers[^1].Next is { } next)
        {
            Assert.True(LookupPosition.TryParse(next.ToString(), out var from));
            answers.Add(await Find(index, now, year, size, from));
        }
        return answers;
    }

    [Fact]
    public async Task The_persons_come_with_their_document_and_without_its_text_and_other_persons_and_the_rest_are_counted()
    {
        DocumentRecord[] documents = [DocumentLookups.Of(Far, url: Url(1)), DocumentLookups.Of(Near + "證人林雅婷到庭。", url: Url(2))];

        var found = await Find(documents, new(documents));

        var person = Assert.Single(found.Persons);
        Assert.Equal((1, 0, null), (found.LeftOut, found.Incomplete.Count, found.Next));
        Assert.Equal(documents[1] with { Text = null, Persons = null, OtherEvents = null }, person.Document);
        Assert.Equal(DocumentLookups.Person(documents[1], "張文華"), person.Person);
    }

    [Fact]
    public async Task Without_a_birth_year_nobody_is_left_out()
    {
        var document = DocumentLookups.Of(Far);

        var found = await Find([document], new(document), year: null);

        Assert.Equal((1, 0), (found.Persons.Count, found.LeftOut));
    }

    [Theory]
    [InlineData(Far, 0, 1)]
    [InlineData(Near, 1, 0)]
    [InlineData("證人林雅婷到庭。", 0, 0)]
    public async Task A_person_is_judged_on_the_page_as_it_is_now(string now, int returned, int leftOut)
    {
        var found = await Find([DocumentLookups.Of(Near + "證人林雅婷到庭。")], new(DocumentLookups.Of(now)));

        Assert.Equal((returned, leftOut, 0), (found.Persons.Count, found.LeftOut, found.Incomplete.Count));
    }

    [Theory]
    [InlineData(2, "31,32|33,34|35,36")]
    [InlineData(5, "31,32,33,34,35|36")]
    [InlineData(6, "31,32,33,34,35,36")]
    public async Task The_answers_of_any_size_hold_every_person_once_in_the_order_of_the_ids(int size, string expected)
    {
        DocumentRecord[] documents = [Document("c", 34, 35, 36), Document("a", 31, 32), Document("b", 33)];

        var answers = await All(new(documents), new(documents), size);

        Assert.Equal(expected, string.Join('|', answers.Select(a => string.Join(',', Ages(a)))));
        Assert.All(answers.SkipLast(1), a => Assert.Equal([LookupIncompleteness.MorePages], a.Incomplete));
        Assert.Empty(answers[^1].Incomplete);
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
    [InlineData("nothing", "33,34|35")]
    [InlineData("b read again", "33,32|34,35")]
    [InlineData("b removed", "35")]
    [InlineData("a and bb added", "33,34|40,35")]
    [InlineData("c removed", "33,34")]
    public async Task What_was_there_throughout_is_never_missed_while_documents_change_between_two_answers(string change, string expected)
    {
        DocumentRecord a = Document("a", 31), b = Document("b", 32, 33, 34), c = Document("c", 35);
        var first = await Find(new(a, b, c), new(a, b, c), size: 2);
        Assert.Equal([31, 32], Ages(first));
        DocumentRecord[] now = change switch
        {
            "b read again" => [a, Document("b", 33, 32, 34) with { FetchedAt = FactDocuments.Fetched.AddDays(1) }, c],
            "b removed" => [a, c],
            "a and bb added" => [a, Document("a1", 39), b, Document("bb", 40), c],
            "c removed" => [a, b],
            _ => [a, b, c],
        };

        List<PersonsFound> rest = [await Find(new(now), new(now), size: 2, from: first.Next)];
        while (rest[^1].Next is { } next) rest.Add(await Find(new(now), new(now), size: 2, from: next));

        Assert.Equal(expected, string.Join('|', rest.Select(r => string.Join(',', Ages(r)))));
    }

    [Fact]
    public async Task A_document_the_position_is_in_and_that_holds_no_reading_now_is_marked()
    {
        var document = Document("b", 32, 33);
        var first = await Find(new(document), new(document), size: 1);

        var rest = await Find(new(document), new(document with { Status = DocumentStatus.Pending }), size: 1, from: first.Next);

        Assert.Empty(rest.Persons);
        Assert.Equal([LookupIncompleteness.DocumentNotRead], rest.Incomplete);
    }

    [Theory]
    [InlineData(500, 1)]
    [InlineData(501, 2)]
    public async Task At_most_five_hundred_documents_are_read_for_an_answer_twenty_at_a_time(int documents, int answers)
    {
        DocumentRecord[] written = [.. Enumerable.Range(1, documents).Select(n => FactDocuments.Read(FactDocuments.Person(1, "張文華")) with { DocumentId = DocumentId.Of(Url(n)) })];
        var now = new ReadOnlyDocuments([.. written.Select(p => p with { Persons = [] })]);

        var first = await Find(new ListedDocuments(written), now);
        Assert.Equal((500, 20), (now.Asked.Sum(a => a.Count), now.Asked.Max(a => a.Count)));
        var all = await All(new(written), now, 100);

        Assert.Empty(first.Persons);
        Assert.Equal(answers == 1 ? [] : [LookupIncompleteness.MorePages], first.Incomplete);
        Assert.Equal((answers, 0), (all.Count, all[^1].Incomplete.Count));
        Assert.Equal(500 + documents, now.Asked.Sum(a => a.Count));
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

        var found = await Find(documents, now is { } status ? new(documents[0], documents[1] with { Status = status }) : new(documents[0]));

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

    [Theory]
    [InlineData("{id}-0-0", true)]
    [InlineData("{id}-3-639000000000000000", true)]
    [InlineData("{id}-3", false)]
    [InlineData("{id}-3-1-1", false)]
    [InlineData("{id}-03-1", false)]
    [InlineData("{id}-+3-1", false)]
    [InlineData("{id}-3-張文華", false)]
    [InlineData("{id}-2147483648-1", false)]
    [InlineData("a{id}-3-1", false)]
    public void A_position_is_read_from_the_text_it_is_written_as_and_no_other(string text, bool read)
    {
        text = text.Replace("{id}", new string('a', 64), StringComparison.Ordinal);

        Assert.Equal((read, read ? text : null), (LookupPosition.TryParse(text, out var position), position?.ToString()));
    }
}
