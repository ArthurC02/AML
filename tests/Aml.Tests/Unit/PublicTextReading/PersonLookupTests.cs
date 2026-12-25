using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PersonLookup), typeof(LookupPosition))]
public class PersonLookupTests
{
    private const string Far = "被告張文華（1950年3月1日生）遭起訴。", Near = "被告張文華（1980年3月1日生）遭起訴。";
    private static readonly DocumentSource[] Both = [DocumentSource.Judgment, DocumentSource.WebPage];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(int n) => $"https://news.example.test/{n}";

    private static Task<PersonsFound> Find(ListedPages index, ReadOnlyPages now, int? year = null, int size = 100, LookupPosition? from = null, params DocumentSource[] sources) =>
        new PersonLookup(index, now, new ManualTimeProvider(FactPages.ReadAt)).FindAsync(new(["張文華"], year, sources is [] ? Both : sources, size, from), Ct);

    // The keys are of the pages as written, the reading of the pages as they are now.
    private static Task<PersonsFound> Find(PageRecord[] written, ReadOnlyPages now, int? year = 1980) => Find(new ListedPages(written), now, year);

    // A page of as many persons of the name as numbers given, each told by the age stated of them.
    private static PageRecord Page(string id, params int[] ages) =>
        FactPages.Read([.. ages.Select((age, i) => FactPages.Person(i + 1, "張文華") with { StatedAge = age })]) with { PageId = PageId.Parse(id.PadRight(64, '0')) };

    private static IEnumerable<int?> Ages(PersonsFound found) => found.Persons.Select(p => p.Person.StatedAge);

    // Every answer of a lookup, as a caller reads them: the position as its text.
    private static async Task<List<PersonsFound>> All(ListedPages index, ReadOnlyPages now, int size, int? year = null)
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
        PageRecord[] pages = [LookupPages.Of(Far, url: Url(1)), LookupPages.Of(Near + "證人林雅婷到庭。", url: Url(2))];

        var found = await Find(pages, new(pages));

        var person = Assert.Single(found.Persons);
        Assert.Equal((1, 0, null), (found.LeftOut, found.Incomplete.Count, found.Next));
        Assert.Equal(pages[1] with { Text = null, Persons = null, OtherEvents = null }, person.Document);
        Assert.Equal(LookupPages.Person(pages[1], "張文華"), person.Person);
    }

    [Fact]
    public async Task Without_a_birth_year_nobody_is_left_out()
    {
        var page = LookupPages.Of(Far);

        var found = await Find([page], new(page), year: null);

        Assert.Equal((1, 0), (found.Persons.Count, found.LeftOut));
    }

    // A page read again since its keys were written: who is on it, and what is stated of them, is the new reading's.
    [Theory]
    [InlineData(Far, 0, 1)]
    [InlineData(Near, 1, 0)]
    [InlineData("證人林雅婷到庭。", 0, 0)]
    public async Task A_person_is_judged_on_the_page_as_it_is_now(string now, int returned, int leftOut)
    {
        var found = await Find([LookupPages.Of(Near + "證人林雅婷到庭。")], new(LookupPages.Of(now)));

        Assert.Equal((returned, leftOut, 0), (found.Persons.Count, found.LeftOut, found.Incomplete.Count));
    }

    // 2 persons, 1 and 3 on three documents; the order is the ids', the split goes through a document, and an answer just filled
    // by the last person is the last.
    [Theory]
    [InlineData(1, "31|32|33|34|35|36")]
    [InlineData(2, "31,32|33,34|35,36")]
    [InlineData(4, "31,32,33,34|35,36")]
    [InlineData(5, "31,32,33,34,35|36")]
    [InlineData(6, "31,32,33,34,35,36")]
    public async Task The_answers_of_any_size_hold_every_person_once_in_the_order_of_the_ids(int size, string expected)
    {
        PageRecord[] pages = [Page("c", 34, 35, 36), Page("a", 31, 32), Page("b", 33)];

        var answers = await All(new(pages), new(pages), size);

        Assert.Equal(expected, string.Join('|', answers.Select(a => string.Join(',', Ages(a)))));
        Assert.All(answers.SkipLast(1), a => Assert.Equal([LookupIncompleteness.MorePages], a.Incomplete));
        Assert.Empty(answers[^1].Incomplete);
    }

    // The persons left out are no part of an answer's size, and each is counted by one answer.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(100)]
    public async Task Who_is_left_out_and_what_was_not_read_is_told_by_one_answer_only(int size)
    {
        PageRecord[] pages = [.. Enumerable.Range(1, 30).Select(n => LookupPages.Of(n % 2 == 0 ? Near : Far, url: Url(n))), LookupPages.Of(Near, url: Url(31)) with { Status = PageStatus.Pending }];

        var answers = await All(new(pages), new(pages), size, 1980);

        Assert.Equal((15, 15, 1), (answers.Sum(a => a.Persons.Count), answers.Sum(a => a.LeftOut), answers.Count(a => a.Incomplete.Contains(LookupIncompleteness.PageNotRead))));
        Assert.All(answers.SkipLast(1), a => Assert.Equal(size, a.Persons.Count));
        Assert.Equal(15, answers.SelectMany(a => a.Persons).Select(p => p.Document.PageId).Distinct().Count());
    }

    // Between two answers of two persons, the first ending inside document b.
    [Theory]
    [InlineData("nothing", "33,34|35")]
    // Read again, its persons in another order: none may be passed by their number, so its first comes a second time.
    [InlineData("b read again", "33,32|34,35")]
    [InlineData("b removed", "35")]
    [InlineData("a and bb added", "33,34|40,35")]
    [InlineData("c removed", "33,34")]
    public async Task What_was_there_throughout_is_never_missed_while_documents_change_between_two_answers(string change, string expected)
    {
        PageRecord a = Page("a", 31), b = Page("b", 32, 33, 34), c = Page("c", 35);
        var first = await Find(new(a, b, c), new(a, b, c), size: 2);
        Assert.Equal([31, 32], Ages(first));
        PageRecord[] now = change switch
        {
            "b read again" => [a, Page("b", 33, 32, 34) with { FetchedAt = FactPages.Fetched.AddDays(1) }, c],
            "b removed" => [a, c],
            "a and bb added" => [a, Page("a1", 39), b, Page("bb", 40), c],
            "c removed" => [a, b],
            _ => [a, b, c],
        };

        List<PersonsFound> rest = [await Find(new(now), new(now), size: 2, from: first.Next)];
        while (rest[^1].Next is { } next) rest.Add(await Find(new(now), new(now), size: 2, from: next));

        Assert.Equal(expected, string.Join('|', rest.Select(r => string.Join(',', Ages(r)))));
    }

    // A document an answer ended inside of, being read again when the next is asked: the rest of it is not known.
    [Fact]
    public async Task A_document_the_position_is_in_and_that_holds_no_reading_now_is_marked()
    {
        var page = Page("b", 32, 33);
        var first = await Find(new(page), new(page), size: 1);

        var rest = await Find(new(page), new(page with { Status = PageStatus.Pending }), size: 1, from: first.Next);

        Assert.Empty(rest.Persons);
        Assert.Equal([LookupIncompleteness.PageNotRead], rest.Incomplete);
    }

    // Pages of nobody any more, so that no person ends the reading before the pages do.
    [Theory]
    [InlineData(500, 1)]
    [InlineData(501, 2)]
    public async Task At_most_five_hundred_pages_are_read_for_an_answer_twenty_at_a_time(int pages, int answers)
    {
        PageRecord[] written = [.. Enumerable.Range(1, pages).Select(n => FactPages.Read(FactPages.Person(1, "張文華")) with { PageId = PageId.Of(Url(n)) })];
        var now = new ReadOnlyPages([.. written.Select(p => p with { Persons = [] })]);

        var first = await Find(new ListedPages(written), now);
        Assert.Equal((500, 20), (now.Asked.Sum(a => a.Count), now.Asked.Max(a => a.Count)));
        var all = await All(new(written), now, 100);

        Assert.Empty(first.Persons);
        Assert.Equal(answers == 1 ? [] : [LookupIncompleteness.MorePages], first.Incomplete);
        Assert.Equal((answers, 0), (all.Count, all[^1].Incomplete.Count));
        Assert.Equal(500 + pages, now.Asked.Sum(a => a.Count));
    }

    // Nobody found in an index with a row that could not be read, or of judgments nobody collected, is not nobody there.
    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(false, 0, true, LookupIncompleteness.IndexRowUnreadable)]
    [InlineData(true, null, true, LookupIncompleteness.JudgmentsNotCollected)]
    [InlineData(true, 1, true, LookupIncompleteness.JudgmentsNotRead)]
    [InlineData(true, null, false)]
    [InlineData(true, 1, false)]
    public async Task An_answer_from_an_index_not_whole_or_without_the_judgments_asked_for_is_marked(bool whole, int? notRead, bool judgments, params LookupIncompleteness[] incomplete)
    {
        var coverage = notRead is { } count ? LookupPages.Collected with { NotRead = count } : null;

        var found = await Find(new ListedPages { Whole = whole, Judgments = coverage }, new ReadOnlyPages(), sources: judgments ? [DocumentSource.Judgment] : [DocumentSource.WebPage]);

        Assert.Empty(found.Persons);
        Assert.Equal(incomplete, found.Incomplete);
        Assert.Equal(new(ListedPages.IndexReadAt, judgments ? coverage : null), found.Coverage);
    }

    // The index tells a document's source, so one not asked for is not read either.
    [Theory]
    [InlineData(1, DocumentSource.Judgment)]
    [InlineData(1, DocumentSource.WebPage)]
    [InlineData(2, DocumentSource.Judgment, DocumentSource.WebPage)]
    public async Task Only_documents_of_the_sources_asked_for_are_read(int read, params DocumentSource[] sources)
    {
        PageRecord[] pages = [LookupPages.Of(Near), LookupPages.Judgment(Near)];
        var now = new ReadOnlyPages(pages);

        var found = await Find(new ListedPages(pages), now, sources: sources);

        Assert.Equal(sources.Order(), found.Persons.Select(p => p.Document.Source).Order());
        Assert.Equal(read, now.Asked.Sum(a => a.Count));
    }

    // Null: the page is gone.
    [Theory]
    [InlineData(PageStatus.Read)]
    [InlineData(PageStatus.Pending, LookupIncompleteness.PageNotRead)]
    [InlineData(PageStatus.Failed, LookupIncompleteness.PageNotRead)]
    [InlineData(PageStatus.Refused, LookupIncompleteness.PageNotRead)]
    [InlineData(null, LookupIncompleteness.PageNotRead)]
    public async Task A_page_that_holds_no_reading_now_is_marked(PageStatus? now, params LookupIncompleteness[] incomplete)
    {
        PageRecord[] pages = [LookupPages.Of(Near, url: Url(1)), LookupPages.Of(Near, url: Url(2))];

        var found = await Find(pages, now is { } status ? new(pages[0], pages[1] with { Status = status }) : new(pages[0]));

        Assert.Equal(now == PageStatus.Read ? 2 : 1, found.Persons.Count);
        Assert.Equal(incomplete, found.Incomplete);
    }

    // Judgments not collected and judgments not read never hold together.
    [Theory]
    [InlineData(null, LookupIncompleteness.MorePages, LookupIncompleteness.JudgmentsNotCollected, LookupIncompleteness.IndexRowUnreadable, LookupIncompleteness.PageNotRead)]
    [InlineData(2, LookupIncompleteness.MorePages, LookupIncompleteness.IndexRowUnreadable, LookupIncompleteness.PageNotRead, LookupIncompleteness.JudgmentsNotRead)]
    public async Task Every_cause_that_holds_is_named_once_in_a_fixed_order(int? notRead, params LookupIncompleteness[] incomplete)
    {
        PageRecord[] pages = [Page("a", 31), Page("b", 32), Page("c", 33), Page("d", 34)];
        var coverage = notRead is { } count ? LookupPages.Collected with { NotRead = count } : null;

        var found = await Find(new ListedPages(pages) { Whole = false, Judgments = coverage }, new([.. pages.Take(2).Select(p => p with { Status = PageStatus.Pending }), .. pages.Skip(2)]), size: 1);

        Assert.Equal(incomplete, found.Incomplete);
    }

    [Theory]
    [InlineData("{id}-0-0", true)]
    [InlineData("{id}-3-639000000000000000", true)]
    [InlineData("", false)]
    [InlineData("{id}", false)]
    [InlineData("{id}-3", false)]
    [InlineData("{id}-3-1-1", false)]
    [InlineData("{id}-03-1", false)]
    [InlineData("{id}-+3-1", false)]
    [InlineData("{id}--1", false)]
    [InlineData("{id}-3-張文華", false)]
    [InlineData("{id}-2147483648-1", false)]
    [InlineData("a{id}-3-1", false)]
    [InlineData(" {id}-3-1", false)]
    public void A_position_is_read_from_the_text_it_is_written_as_and_no_other(string text, bool read)
    {
        text = text.Replace("{id}", new string('a', 64), StringComparison.Ordinal);

        Assert.Equal((read, read ? text : null), (LookupPosition.TryParse(text, out var position), position?.ToString()));
    }
}
