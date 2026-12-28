using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformDocuments))]
public class PlatformReadDocumentTests
{
    private const string Judgment = "TPDM,115,金訴,101,20261130,1";

    [Fact]
    public async Task A_rich_read_document_maps_and_each_person_s_key_is_the_bank_s_own()
    {
        var read = await GetAsync(ReadDocuments.Rich().With("persons/0/profileKey", "\"DJ:99999\""));

        var person = Assert.Single(read!.Persons!);
        Assert.Equal(($"WEB:{Id}-1", "遭起訴", 2, "v1"), (person.ProfileKey.ToString(), person.StageReaders![1].Quote, person.Mentions[0].At, read.Model!.Version));
    }

    [Fact]
    public async Task Two_persons_under_one_wire_key_take_their_own_keys_in_document_order()
    {
        var document = ReadDocuments.Rich();
        document["persons"]!.AsArray().Add(document["persons"]![0]!.DeepClone());

        Assert.Equal([$"WEB:{Id}-1", $"WEB:{Id}-2"], (await GetAsync(document))!.Persons!.Select(p => p.ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_read_document_without_a_publication_date_maps_with_its_source_MISSING()
    {
        var read = await GetAsync(ReadDocuments.Rich().With("publishedOn", null).With("publishedOnSource", "\"MISSING\""));

        Assert.Equal(((PartialDate?)null, (PublicationSource?)PublicationSource.Missing), (read!.PublishedOn, read.PublishedOnSource));
    }

    [Theory]
    [InlineData("url", null, "no valid value at $.document.")]
    [InlineData("url", "\"HTTPS://news.example.test/case/7\"", "lacks a valid url.")]
    [InlineData("url", "\"https://news.example.test/case/8\"", "lacks a valid url.")]
    [InlineData("status", "\"DONE\"", "$.document.status.")]
    [InlineData("requestedAt", null, "no valid value at $.document.")]
    [InlineData("fetchedAt", null, "lacks a valid fetchedAt.")]
    [InlineData("text", null, "lacks a valid text.")]
    [InlineData("contentHash", "\"ab12\"", "contentHash")]
    [InlineData("contentHash", "\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"", "contentHash")]
    [InlineData("publishedOnSource", "\"MISSING\"", "publishedOn")]
    [InlineData("publishedOn", null, "publishedOn")]
    [InlineData("publishedOn", """{"year":1985}""", "publishedOn")]
    [InlineData("publishedOn", """{"year":2026,"month":12,"day":7}""", "publishedOn")]
    [InlineData("persons", null, "lacks a valid persons.")]
    [InlineData("persons/0/name", null, "no valid value at $.document.persons[0].")]
    [InlineData("persons/0/name", "\"王大明\"", "$.document.persons[0].name")]
    [InlineData("persons/0/name", "\" \"", "$.document.persons[0].name")]
    [InlineData("persons/0/forms", null, "no valid value at $.document.persons[0].")]
    [InlineData("persons/0/forms", "[null]", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/forms", """[" "]""", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/forms", """["王大明"]""", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/readBy", "1", "$.document.persons[0].readBy")]
    [InlineData("persons/0/readBy", "\"1\"", "$.document.persons[0].readBy")]
    [InlineData("persons/0/readBy", "\"rule_read\"", "$.document.persons[0].readBy")]
    [InlineData("persons/0/stage", "\"PAROLED\"", "$.document.persons[0].stage.")]
    [InlineData("persons/0/stageBasis", "\"MADE_UP\"", "$.document.persons[0].stageBasis")]
    [InlineData("persons/0/stageReasonCodes", """["DOCUMENT_STAGE_NOT_READ"]""", "$.document.persons[0].stageReasonCodes[0]")]
    [InlineData("persons/0/stageReaders/0/reader", null, "$.document.persons[0].stageReaders[0].")]
    [InlineData("persons/0/stageReaders/0/reader", "\"oracle\"", "$.document.persons[0].stageReaders[0].reader")]
    [InlineData("persons/0/stageReaders/0/basis", "\"MADE_UP\"", "$.document.persons[0].stageReaders[0].basis")]
    [InlineData("persons/0/stageReaders/1/quote", "\"遭判刑\"", "$.document.persons[0].stageReaders[1].quote")]
    [InlineData("persons/0/stageReaders/1/item", "2", "$.document.persons[0].stageReaders[1].item")]
    [InlineData("persons/0/stageReaders/1/pattern", "\"STAGE_KEYWORD\"", "$.document.persons[0].stageReaders[1].pattern")]
    [InlineData("persons/0/stageReaders/1/outcome", "\"MADE_UP\"", "$.document.persons[0].stageReaders[1].outcome")]
    [InlineData("persons/0/mentions/0/at", null, "$.document.persons[0].mentions[0].")]
    [InlineData("persons/0/mentions/0/at", "-1", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/at", "30", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/at", "3", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/length", "0", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/identifiers/0/at", "99", "$.document.persons[0].identifiers[0].at")]
    [InlineData("persons/0/identifiers/0/at", "7", "$.document.persons[0].identifiers[0].at")]
    [InlineData("persons/0/events/0/event", null, "$.document.persons[0].events[0].")]
    [InlineData("persons/0/events/0/at", "999", "$.document.persons[0].events[0].at")]
    [InlineData("persons/0/events/0/event/quote", "\"遭判刑。\"", "$.document.persons[0].events[0].quote")]
    [InlineData("persons/0/events/0/event/actor", "\"王大明\"", "$.document.persons[0].events[0].actor")]
    [InlineData("model/entities/0/name", "\"王大明\"", "$.document.model.entities[0].name")]
    [InlineData("model/entities/0/events/0/quote", "\"遭判刑。\"", "$.document.model.entities[0].events[0].quote")]
    [InlineData("publishedOn", """{"year":1900,"month":1,"day":1}""", "publishedOn")]
    [InlineData("persons/0/forms", "[7]", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/readBy", "\"SOMEONE\"", "$.document.persons[0].readBy")]
    public Task A_read_document_its_reading_cannot_have_given_refuses_the_answer(string member, string? value, string at) =>
        RefusedAsync(ReadDocuments.Rich().With(member, value), at);

    [Fact]
    public async Task A_property_repeated_refuses_the_answer()
    {
        var twice = ReadDocuments.Rich().ToJsonString().Replace("\"readBy\":\"RULE_READ\"", "\"readBy\":\"RULE_READ\",\"readBy\":\"MODEL_READ\"", StringComparison.Ordinal);

        Assert.Equal("The platform's getDocument answer holds no valid value at $.document.persons[0].readBy.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => GetAsync(twice))).Message);
    }

    private static Task<DocumentRecord?> GetJudgment(DocumentId documentId)
    {
        var document = ReadDocuments.Rich().With("documentId", $"\"{documentId}\"").With("judgmentId", $"\"{Judgment}\"");
        return Client(PlatformStub.Document(documentId, document.ToJsonString())).GetAsync(documentId, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_court_judgment_is_taken_under_its_own_id_and_so_are_its_persons()
    {
        var document = await GetJudgment(DocumentId.Of($"JY:{Judgment}"));

        Assert.Equal(($"JY:{Judgment}", $"JY:{Judgment}-1"), (document!.DocumentKey, Assert.Single(document.Persons!).ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_judgment_answered_under_a_web_page_s_id_refuses_the_answer() =>
        Assert.Equal("The platform's document lacks a valid judgmentId.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => GetJudgment(Id))).Message);

    [Theory]
    [InlineData("REFUSED", "publishedOn", "{\"year\":2026}", "publishedOn")]
    [InlineData("FAILED", "publishedOnSource", "\"MISSING\"", "publishedOn")]
    [InlineData("REFUSED", "problem", null, "problem")]
    [InlineData("FAILED", "problem", null, "problem")]
    [InlineData("FAILED", "fetchedAt", null, "fetchedAt")]
    public async Task A_document_not_read_has_its_problem_and_fetch_time_and_no_publication(string status, string property, string? value, string field)
    {
        var whole = (await GetAsync(NotRead(status)))!;

        Assert.Equal((Enum.Parse<DocumentStatus>(status, ignoreCase: true), "ROBOTS_DISALLOWED"), (whole.Status, whole.Problem));
        await RefusedAsync(NotRead(status).With(property, value), $"The platform's document lacks a valid {field}.");
    }
}
