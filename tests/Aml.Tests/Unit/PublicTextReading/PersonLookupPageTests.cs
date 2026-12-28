using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Lookups;
using static Aml.Tests.Unit.PublicTextReading.LookedUpPersons;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PersonLookup), typeof(LookupPosition))]
public class PersonLookupPageTests
{
    private static IEnumerable<int?> Ages(PersonsFound found) => found.Persons.Select(p => p.Person.StatedAge);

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
        DocumentRecord[] written = [.. Enumerable.Range(1, documents).Select(n => FactDocuments.Read(FactDocuments.Person(1, "張文華")) with { DocumentId = DocumentId.Of($"https://news.example.test/{n}") })];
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
