using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The bank side's client of readUrls, getDocument and getDocuments (platform-contract.md): only the URLs in the body
/// of POST /v1/documents, only page ids in the body of POST /v1/documents/lookup or the path of GET
/// /v1/documents/{pageId}; 200 and 404 mapped; every answer checked before use, a missing or unknown value refusing the
/// whole answer; the job's ids never taken. A Case's pages pinned through it: Unit/Cases/PagePinningTests.
/// </summary>
[Unit(typeof(PlatformDocuments))]
public class PlatformDocumentsTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly PageId PageId = PageId.Of(Url);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private const string Person = """{"profileKey":"WEB:{id}-1","name":"張文華","forms":["張文華"],"roles":["被告"],"mentions":[{"at":2,"length":3}],"identifiers":[],"statedBirthDates":[],"stage":"INDICTED","stageReasonCodes":[],"events":[],"readBy":"RULE_READ"}""";

    private static string ReadPage(string? id = null) =>
        """{"pageId":"{id}","url":"https://news.example.test/case/7","status":"READ","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","contentHash":"{hash}","text":"被告張文華涉嫌詐欺，遭起訴。","persons":[{person}],"otherEvents":[],"publishedOn":{"year":2026,"month":12,"day":4},"publishedOnSource":"METADATA","source":"WEB_PAGE","documentKey":"WEB:{id}"}"""
            .Replace("{person}", Person, StringComparison.Ordinal).Replace("{id}", id ?? PageId.ToString(), StringComparison.Ordinal).Replace("{hash}", Hash, StringComparison.Ordinal);

    private static readonly string Hash = new('a', 64);

    private static readonly string PendingReceipt =
        $$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}""";

    /// <summary>A getDocuments page line: the page id and its document's JSON, or null.</summary>
    private static string Line(PageId pageId, string? document) => $$"""{"schemaVersion":2,"pageId":"{{pageId}}","document":{{document ?? "null"}}}""";

    /// <summary>The last line of a getDocuments answer, naming the ids still pending.</summary>
    private static string End(params string[] pending) =>
        End("\"end\":true,", pending.Length == 0 ? "\"complete\":true," : "\"complete\":false,", pending);

    private static string End(string end, string complete, string[] pending) =>
        $$"""{"schemaVersion":2,{{end}}{{complete}}"pending":[{{string.Join(',', pending.Select(p => $"\"{p}\""))}}]}""";

    /// <summary>A getDocuments answer: the lines given, each ended by a line feed.</summary>
    private static HttpResponseMessage Streamed(params string[] lines) =>
        new(HttpStatusCode.OK) { Content = new StringContent(string.Concat(lines.Select(l => l + "\n")), Encoding.UTF8, GetDocumentsRequest.MediaType) };

    /// <summary>A readUrls answer: each entry a receipt's JSON wrapped as {receipt}.</summary>
    private static string Receipts(params string[] receipts) =>
        $$"""{"schemaVersion":2,"pages":[{{string.Join(',', receipts.Select(r => $$"""{"receipt":{{r}}}"""))}}]}""";

    private static PlatformDocuments Client(PlatformStub platform, Action<string, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    // The URLs alone: no wait, no text asked for. Of the answer the head line is read, and what comes after it is left.
    [Theory]
    [InlineData("application/json", "")]
    [InlineData("application/x-ndjson", "\n<html>never read</html>\n")]
    public async Task ReadUrls_posts_only_the_urls_without_trace_context_and_a_pending_page_s_receipt_comes_back(string mediaType, string rest)
    {
        var ct = TestContext.Current.CancellationToken;
        var observed = new List<(string, int?)>();
        var platform = PlatformStub.Replying(HttpStatusCode.OK, Receipts(PendingReceipt) + rest, mediaType);
        using var source = new ActivitySource("platform-documents-test");
        using var listener = new StoppedActivities(source.Name);
        using var activity = source.StartActivity("submit")!;
        activity.SetBaggage("aml.case_id", "c-1");

        var page = Assert.Single(await Client(platform, (operation, status, _) => observed.Add((operation, status))).SubmitAsync([Url], ct));

        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/documents"), (request.Method, request.RequestUri!.AbsoluteUri));
        Assert.Equal("""{"urls":["https://news.example.test/case/7"]}""", body);
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal(["Content-Type"], request.Content!.Headers.Where(h => h.Key != "Content-Length").Select(h => h.Key));
        Assert.Equal(new PageReceipt(PageId, Url, PageStatus.Pending, T0), page);
        Assert.Equal([("readUrls", (int?)200)], observed);
    }

    // A receipt of a page fetched is taken as stored: its status, problem and times.
    [Theory]
    [InlineData("READ", null)]
    [InlineData("REFUSED", "ROBOTS_DISALLOWED")]
    public async Task ReadUrls_answered_with_a_settled_page_s_receipt_is_the_receipt_as_stored(string status, string? problem)
    {
        var receipt = $$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-04T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00"{{(problem is null ? "" : $",\"problem\":\"{problem}\"")}}}""";

        var page = await Client(PlatformStub.Replying(HttpStatusCode.OK, Receipts(receipt))).SubmitOneAsync(Url, transient: false, TestContext.Current.CancellationToken);

        Assert.Equal(new PageReceipt(PageId, Url, Enum.Parse<PageStatus>(status, ignoreCase: true), T0.AddDays(-1), problem, T0), page);
    }

    // getDocument tells the status alone; a READ page's text, which every quote is checked against, is getDocuments'.
    [Fact]
    public async Task A_read_page_is_asked_for_by_its_id_in_the_path_then_with_its_text_by_getDocuments()
    {
        var observed = new List<(string, int?)>();
        var platform = PlatformStub.Page(PageId, ReadPage());

        var page = await Client(platform, (operation, status, _) => observed.Add((operation, status))).GetAsync(PageId, TestContext.Current.CancellationToken);

        Assert.Equal([(HttpMethod.Get, $"http://platform.test/v1/documents/{PageId}", ""),
            (HttpMethod.Post, "http://platform.test/v1/documents/lookup", $$"""{"pageIds":["{{PageId}}"],"includeText":true}""")],
            platform.Sent.Select(s => (s.Request.Method, s.Request.RequestUri!.AbsoluteUri, s.Body)));
        Assert.All(platform.Sent, s => Assert.Equal(["Accept"], s.Request.Headers.Select(h => h.Key)));
        Assert.Equal((PageStatus.Read, "被告張文華涉嫌詐欺，遭起訴。"), (page!.Status, page.Text));
        Assert.Equal([("getDocument", (int?)200), ("getDocuments", (int?)200)], observed);
    }

    [Fact]
    public async Task A_page_still_pending_is_one_getDocument_request()
    {
        var platform = PlatformStub.Page(PageId, PendingReceipt);

        var page = await Client(platform).GetAsync(PageId, TestContext.Current.CancellationToken);

        Assert.Equal((PageStatus.Pending, HttpMethod.Get), (page!.Status, Assert.Single(platform.Sent).Request.Method));
    }

    [Fact]
    public async Task GetDocument_answered_404_is_no_such_page()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.NotFound, """{"type":"/api/v1/codes/NOT_FOUND"}""", "application/problem+json");

        Assert.Null(await Client(platform).GetAsync(PageId, TestContext.Current.CancellationToken));
    }

    // A missing or unknown value would read as a default (an empty text, stage UNKNOWN): the whole answer is refused.
    [Theory]
    [InlineData("", "url", null, "url")]
    [InlineData("", "status", null, "status")]
    [InlineData("", "status", "\"DONE\"", "status")]
    [InlineData("", "requestedAt", null, "requestedAt")]
    [InlineData("", "fetchedAt", null, "fetchedAt")]
    [InlineData("", "text", null, "text")]
    [InlineData("", "contentHash", null, "contentHash")]
    [InlineData("", "persons", null, "persons")]
    [InlineData("", "persons", "{}", "persons")]
    [InlineData("person", "profileKey", null, "persons[].profileKey")]
    [InlineData("person", "name", null, "persons[].name")]
    [InlineData("person", "stage", null, "persons[].stage")]
    [InlineData("person", "stage", "\"PAROLED\"", "persons[].stage")]
    [InlineData("person", "readBy", null, "persons[].readBy")]
    [InlineData("person", "forms", null, "persons[].forms")]
    [InlineData("person", "mentions", "3", "persons[].mentions")]
    public async Task A_read_page_without_a_mandatory_field_refuses_the_answer(string on, string property, string? value, string field)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        var target = on == "person" ? document["persons"]![0]!.AsObject() : document;
        target.Remove(property);
        if (value is not null) target[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform's document lacks a valid {field}.", e.Message);
    }

    // What the outer shape allows but the contract does not: every enum by its name only, no null or other entry in a list,
    // the URL canonical and the page id's, the hash a SHA-256, the publication pair as a reading gives it.
    [Theory]
    [InlineData("person", "readBy", "1", "persons[].readBy")]
    [InlineData("person", "readBy", "\"1\"", "$.document.persons[0].readBy")]
    [InlineData("person", "readBy", "\"SOMEONE\"", "$.document.persons[0].readBy")]
    [InlineData("person", "readBy", "\"rule_read\"", "$.document.persons[0].readBy")]
    [InlineData("person", "stage", "4", "persons[].stage")]
    [InlineData("", "status", "1", "status")]
    [InlineData("", "publishedOnSource", "0", "$.document.publishedOnSource")]
    [InlineData("person", "forms", "[null]", "$.document.persons[0].forms[0]")]
    [InlineData("person", "forms", "[7]", "$.document.persons[0].forms[0]")]
    [InlineData("person", "roles", "[\"被告\",null]", "$.document.persons[0].roles[1]")]
    [InlineData("person", "stageReasonCodes", "[{}]", "$.document.persons[0].stageReasonCodes[0]")]
    [InlineData("person", "mentions", "[null]", "$.document.persons[0].mentions[0]")]
    [InlineData("", "url", "\"HTTPS://news.example.test/case/7\"", "url")]
    [InlineData("", "url", "\"https://news.example.test/case/8\"", "url")]
    [InlineData("", "url", "\"not a url\"", "url")]
    [InlineData("", "contentHash", "\"ab12\"", "contentHash")]
    [InlineData("", "contentHash", "\"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"", "contentHash")]
    [InlineData("", "publishedOnSource", null, "publishedOn")]
    [InlineData("", "publishedOnSource", "\"MISSING\"", "publishedOn")]
    [InlineData("", "publishedOn", null, "publishedOn")]
    public async Task A_value_the_contract_does_not_allow_refuses_the_answer(string on, string property, string? value, string at)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        var target = on == "person" ? document["persons"]![0]!.AsObject() : document;
        target.Remove(property);
        if (value is not null) target[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    private const string Judgment = "TPDM,115,金訴,101,20261130,1";

    private static Task<PageRecord?> GetJudgment(PageId pageId)
    {
        var document = JsonNode.Parse(ReadPage(pageId.ToString()))!.AsObject();
        document["judgmentId"] = Judgment;
        document["source"] = "JUDGMENT";
        document["documentKey"] = $"JY:{Judgment}";
        return Client(PlatformStub.Page(pageId, document.ToJsonString())).GetAsync(pageId, TestContext.Current.CancellationToken);
    }

    // Its address is its source's, never what its id is made from.
    [Fact]
    public async Task A_court_judgment_is_taken_under_its_own_id_and_so_are_its_persons()
    {
        var page = await GetJudgment(PageId.Of($"JY:{Judgment}"));

        Assert.Equal(($"JY:{Judgment}", $"JY:{Judgment}-1"), (page!.DocumentKey, Assert.Single(page.Persons!).ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_judgment_answered_under_a_web_page_s_id_refuses_the_answer() =>
        Assert.Equal("The platform's document lacks a valid judgmentId.", (await Assert.ThrowsAsync<InvalidDataException>(() => GetJudgment(PageId))).Message);

    // The value checked is the value used: a property repeated refuses the answer, and so does a key in another casing (a
    // property the wire type does not have), so neither can be read silently.
    [Theory]
    [InlineData("\"readBy\":\"RULE_READ\",\"readBy\":\"MODEL_READ\"", "$.document.persons[0].readBy")]
    public async Task A_property_repeated_or_in_another_casing_refuses_the_answer(string pair, string at)
    {
        var client = Client(PlatformStub.Page(PageId, ReadPage().Replace("\"readBy\":\"RULE_READ\"", pair, StringComparison.Ordinal)));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => client.GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform's document lacks a valid {at}.", e.Message);
    }

    [Theory]
    [InlineData("REFUSED", "publishedOn", "{\"year\":2026}")]
    [InlineData("FAILED", "publishedOnSource", "\"MISSING\"")]
    public async Task A_page_not_read_with_a_publication_refuses_the_answer(string status, string property, string value)
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        document[property] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's document lacks a valid publishedOn.", e.Message);
    }

    [Fact]
    public async Task A_read_page_without_a_publication_date_maps_with_its_source_MISSING()
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document.Remove("publishedOn");
        document["publishedOnSource"] = "MISSING";

        var page = await Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken);

        Assert.Equal(((PartialDate?)null, (PublicationSource?)PublicationSource.Missing), (page!.PublishedOn, page.PublishedOnSource));
    }

    private const string RichText = "被告張文華（男，45歲）涉嫌詐欺，遭起訴。";

    /// <summary>A READ page with every nested member a reading gives: a person with an identifier, stage readers with a quote,
    /// an event, and the news models' readout; as the platform stores it (AmlJson).</summary>
    private static JsonObject RichPage()
    {
        var indictment = new NewsEvent(NewsEventType.Indictment, NewsCertainty.Stated, NewsSource.Media, "張文華", NewsMatch.OtherPerson, null, null, null, ["詐欺"], [],
            null, null, null, false, "遭起訴。");
        var person = new PagePerson(ProfileKey.Of($"WEB:{PageId}-1"), "張文華", ["張文華"], ["被告"], NewsParty.Suspect, [new PageMention(2, 3)],
            [new PageIdentifier(NewsIdentifierKind.Gender, "男", null, 6)], 45, [], Gender.Male, LegalStage.Indicted, "STAGE_KEYWORD",
            [new StageReaderResult(StageReaderNames.Rules, LegalStage.Indicted, "STAGE_KEYWORD"), new StageReaderResult(StageReaderNames.LanguageModel, LegalStage.Indicted, Quote: "遭起訴", QuoteInText: true)],
            [], [new PageEvent(indictment, 17)], PersonReadBy.RuleRead);
        var model = new NewsModelReadout("v1", [new NewsModelEntity("張文華", [], false, NewsParty.Suspect, true, 1, [new NewsModelEvent(NewsEventType.Indictment, NewsCertainty.Stated, 0.9, "遭起訴。")], [])]);
        var page = new PageRecord(PageId, Url, PageStatus.Read, T0, null, Url, "text/html", "詐欺案", T0, Hash, RichText, [person], [], model,
            new PartialDate(2026, 12, 4), PublicationSource.Metadata);
        return JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(page, AmlJson.Options))!.AsObject();
    }

    private static Task<PageRecord?> GetRich(JsonObject document) =>
        Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_rich_read_page_maps_and_each_person_s_key_is_the_bank_s_own()
    {
        var document = RichPage();
        document["persons"]![0]!["profileKey"] = "DJ:99999";

        var page = await GetRich(document);

        var person = Assert.Single(page!.Persons!);
        Assert.Equal(($"WEB:{PageId}-1", "遭起訴", 2, "v1"), (person.ProfileKey.ToString(), person.StageReaders![1].Quote, person.Mentions[0].At, page.Model!.Version));
    }

    // Two persons the platform gives one key, or keys out of order: the bank numbers them itself, in the page's order.
    [Fact]
    public async Task Two_persons_under_one_wire_key_take_their_own_keys_in_page_order()
    {
        var document = RichPage();
        var second = document["persons"]![0]!.DeepClone();
        document["persons"]!.AsArray().Add(second);

        var page = await GetRich(document);

        Assert.Equal([$"WEB:{PageId}-1", $"WEB:{PageId}-2"], page!.Persons!.Select(p => p.ProfileKey.ToString()));
    }

    /// <param name="member">A path into the document, '/' between steps.</param>
    /// <param name="value">The member's new JSON value; null: the member left out.</param>
    /// <param name="at">The path the refusal names.</param>
    [Theory]
    // A nested member the contract makes mandatory, which would read as a default.
    [InlineData("persons/0/stageReaders/0/reader", null, "$.document.persons[0].stageReaders[0].reader")]
    [InlineData("persons/0/identifiers/0/kind", null, "$.document.persons[0].identifiers[0].kind")]
    [InlineData("persons/0/mentions/0/at", null, "$.document.persons[0].mentions[0].at")]
    [InlineData("persons/0/mentions/0/length", null, "$.document.persons[0].mentions[0].length")]
    [InlineData("persons/0/events/0/event", null, "$.document.persons[0].events[0].event")]
    [InlineData("persons/0/events/0/event/type", null, "$.document.persons[0].events[0].event.type")]
    [InlineData("persons/0/events/0/event/final", null, "$.document.persons[0].events[0].event.final")]
    [InlineData("persons/0/events/0/event/quote", null, "$.document.persons[0].events[0].event.quote")]
    [InlineData("model/version", null, "$.document.model.version")]
    [InlineData("model/entities/0/organisation", null, "$.document.model.entities[0].organisation")]
    [InlineData("model/entities/0/events/0/probability", null, "$.document.model.entities[0].events[0].probability")]
    // A publication date readText would refuse, or one after the fetch.
    [InlineData("publishedOn", """{"year":1985}""", "publishedOn")]
    [InlineData("publishedOn", """{"year":1900,"month":1,"day":1}""", "publishedOn")]
    [InlineData("publishedOn", """{"year":2026,"month":12,"day":7}""", "publishedOn")]
    // Names, forms and mentions not written in the text.
    [InlineData("persons/0/forms", """[" "]""", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/forms", """["王大明"]""", "$.document.persons[0].forms[0]")]
    [InlineData("persons/0/name", "\"王大明\"", "$.document.persons[0].name")]
    [InlineData("persons/0/name", "\" \"", "$.document.persons[0].name")]
    [InlineData("persons/0/mentions/0/at", "-1", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/at", "30", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/at", "3", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/mentions/0/length", "0", "$.document.persons[0].mentions[0]")]
    [InlineData("persons/0/identifiers/0/at", "99", "$.document.persons[0].identifiers[0].at")]
    [InlineData("persons/0/identifiers/0/at", "7", "$.document.persons[0].identifiers[0].at")]
    [InlineData("persons/0/events/0/at", "999", "$.document.persons[0].events[0].at")]
    // Quotes not in the text.
    [InlineData("persons/0/stageReaders/1/quote", "\"遭判刑\"", "$.document.persons[0].stageReaders[1].quote")]
    [InlineData("persons/0/events/0/event/quote", "\"遭判刑。\"", "$.document.persons[0].events[0].quote")]
    [InlineData("persons/0/events/0/event/actor", "\"王大明\"", "$.document.persons[0].events[0].actor")]
    [InlineData("model/entities/0/name", "\"王大明\"", "$.document.model.entities[0].name")]
    [InlineData("model/entities/0/events/0/quote", "\"遭判刑。\"", "$.document.model.entities[0].events[0].quote")]
    // Values outside their known sets.
    [InlineData("persons/0/stageReaders/0/reader", "\"oracle\"", "$.document.persons[0].stageReaders[0].reader")]
    [InlineData("persons/0/stageReaders/1/item", "2", "$.document.persons[0].stageReaders[1].item")]
    [InlineData("persons/0/stageReaders/0/basis", "\"MADE_UP\"", "$.document.persons[0].stageReaders[0].basis")]
    [InlineData("persons/0/stageReaders/1/pattern", "\"STAGE_KEYWORD\"", "$.document.persons[0].stageReaders[1].pattern")]
    [InlineData("persons/0/stageReaders/1/outcome", "\"MADE_UP\"", "$.document.persons[0].stageReaders[1].outcome")]
    [InlineData("persons/0/stageBasis", "\"MADE_UP\"", "$.document.persons[0].stageBasis")]
    [InlineData("persons/0/stageReasonCodes", """[""]""", "$.document.persons[0].stageReasonCodes[0]")]
    [InlineData("persons/0/stageReasonCodes", """["PAGE_STAGE_NOT_READ"]""", "$.document.persons[0].stageReasonCodes[0]")]
    [InlineData("persons/0/party", "\"BYSTANDER\"", "$.document.persons[0].party")]
    public async Task A_read_page_its_reading_cannot_have_given_refuses_the_answer(string member, string? value, string at)
    {
        var document = RichPage();
        var steps = member.Split('/');
        var parent = steps[..^1].Aggregate((JsonNode)document, (node, step) => int.TryParse(step, out var i) ? node[i]! : node[step]!).AsObject();
        parent.Remove(steps[^1]);
        if (value is not null) parent[steps[^1]] = JsonNode.Parse(value);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => GetRich(document));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    // The pages of one Case or batch in one getDocuments request, the distinct page ids in its body with includeText (waitSeconds
    // only when there is a wait), then each line as the platform gives it, an unknown page null.
    [Theory]
    [InlineData(0, "")]
    [InlineData(30, ",\"waitSeconds\":30")]
    public async Task The_pages_of_one_request_are_one_getDocuments_request_read_a_line_at_a_time(int waitSeconds, string waitField)
    {
        var ct = TestContext.Current.CancellationToken;
        var observed = new List<(string, int?)>();
        var unknown = PageId.Parse(new string('0', 64));
        var platform = new PlatformStub(_ => Streamed(Line(unknown, null), Line(PageId, ReadPage()), End()));

        var pages = await Client(platform, (operation, status, _) => observed.Add((operation, status)))
            .GetAllAsync([unknown, PageId, PageId], TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct);

        Assert.Equal([(unknown, (PageId?)null), (PageId, PageId)], pages.Select(p => (p.PageId, p.Page?.PageId)));
        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/documents/lookup", $$"""{"pageIds":["{{unknown}}","{{PageId}}"]{{waitField}},"includeText":true}"""), (request.Method, request.RequestUri!.AbsoluteUri, body));
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal([("getDocuments", (int?)200)], observed);
    }

    // A bad line after a valid one: a stream cut before its last line, or a line that is not JSON, is unavailability; a line
    // that is JSON but not the contract's (each page line checked as getDocument's answer is) is refused as any answer is. The
    // page yielded before it stays yielded; the read does not end as if whole.
    [Theory]
    [InlineData("cut", nameof(PlatformUnavailableException), "The platform's answer ended before its last line.")]
    [InlineData("html", nameof(PlatformUnavailableException), "Something other than the platform answered: a line of the answer does not parse as JSON.")]
    [InlineData("another", nameof(InvalidDataException), "The platform answered with another page than the one asked for.")]
    [InlineData("twice", nameof(InvalidDataException), "The platform answered a page twice.")]
    [InlineData("pending", nameof(InvalidDataException), "The platform answered a page still PENDING as settled.")]
    [InlineData("unfaithful", nameof(InvalidDataException), "The platform's document holds no valid value at $.document.persons[0].name.")]
    [InlineData("end", nameof(InvalidDataException), "The platform's last line does not name every page asked for and not answered.")]
    [InlineData("version", nameof(InvalidDataException), "The platform's answer has no valid schemaVersion.")]
    [InlineData("heartbeat", nameof(InvalidDataException), "The platform's heartbeat names a page not asked for or already answered.")]
    [InlineData("heartbeat-unasked", nameof(InvalidDataException), "The platform's heartbeat names a page not asked for or already answered.")]
    [InlineData("heartbeat-version", nameof(InvalidDataException), "The platform answered schemaVersion 3; this client reads 2 and refuses a newer one.")]
    public async Task A_bad_line_after_a_valid_one_fails_the_read_and_the_valid_page_stays_yielded(string bad, string exception, string message)
    {
        var ct = TestContext.Current.CancellationToken;
        var other = PageId.Parse(new string('f', 64));
        string[] lines = bad switch
        {
            "cut" => [Line(other, null)],
            "html" => [Line(other, null), "<html>busy</html>"],
            "another" => [Line(other, null), Line(PageId.Parse(new string('e', 64)), null)],
            "twice" => [Line(other, null), Line(other, null)],
            "pending" => [Line(other, null), Line(PageId, PendingReceipt)],
            "unfaithful" => [Line(other, null), Line(PageId, ReadPage().Replace("\"name\":\"張文華\"", "\"name\":\"李四\"", StringComparison.Ordinal))],
            "end" => [Line(other, null), End()],
            "heartbeat" => [Line(other, null), $$"""{"schemaVersion":2,"waiting":["{{other}}"]}"""],
            "heartbeat-unasked" => [Line(other, null), $$"""{"schemaVersion":2,"waiting":["{{new string('e', 64)}}"]}"""],
            "heartbeat-version" => [Line(other, null), $$"""{"schemaVersion":3,"waiting":["{{PageId}}"]}"""],
            _ => [Line(other, null), $$"""{"pageId":"{{PageId}}","document":null}"""],
        };
        var yielded = new List<PageId>();

        var e = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var page in Client(new PlatformStub(_ => Streamed(lines))).GetAllAsync([other, PageId], TimeSpan.Zero, ct)) yielded.Add(page.PageId);
        });

        Assert.Equal((exception, message), (e.GetType().Name, e.Message));
        Assert.Equal([other], yielded);
    }

    // The last line says the stream ended (end), and complete exactly when no id is pending: any other pair is refused, and so
    // is a line without one of them.
    [Theory]
    [InlineData("\"end\":true,", "\"complete\":true,", false, null)]
    [InlineData("\"end\":true,", "\"complete\":false,", true, null)]
    [InlineData("\"end\":true,", "\"complete\":true,", true, "The platform's last line contradicts itself: its end or its complete is not what its pending says.")]
    [InlineData("\"end\":true,", "\"complete\":false,", false, "The platform's last line contradicts itself: its end or its complete is not what its pending says.")]
    [InlineData("\"end\":false,", "\"complete\":true,", false, "The platform's last line contradicts itself: its end or its complete is not what its pending says.")]
    [InlineData("\"end\":false,", "\"complete\":false,", true, "The platform's last line contradicts itself: its end or its complete is not what its pending says.")]
    [InlineData("\"end\":true,", "", true, "The platform's document lacks a valid $.complete.")]
    [InlineData("", "\"complete\":true,", false, "The platform's document lacks a valid pageId.")]
    public async Task The_last_line_s_end_and_complete_agree_with_its_pending(string end, string complete, bool pending, string? message)
    {
        var ct = TestContext.Current.CancellationToken;
        string[] lines = pending ? [End(end, complete, [PageId.ToString()])] : [Line(PageId, null), End(end, complete, [])];
        var client = Client(new PlatformStub(_ => Streamed(lines)));

        if (message is null) Assert.Equal(pending ? 0 : 1, (await client.GetAllAsync([PageId], TimeSpan.Zero, ct).ToListAsync(ct)).Count);
        else Assert.Equal(message, (await Assert.ThrowsAsync<InvalidDataException>(async () => await client.GetAllAsync([PageId], TimeSpan.Zero, ct).ToListAsync(ct))).Message);
    }

    [Theory]
    [InlineData("REFUSED", "problem", "problem")]
    [InlineData("FAILED", "problem", "problem")]
    [InlineData("FAILED", "fetchedAt", "fetchedAt")]
    public async Task A_page_not_read_without_its_problem_or_fetch_time_refuses_the_answer(string status, string property, string field)
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"{{status}}","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        var whole = (await Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken))!;
        Assert.Equal((Enum.Parse<PageStatus>(status, ignoreCase: true), "ROBOTS_DISALLOWED"), (whole.Status, whole.Problem));
        document.Remove(property);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal($"The platform's document lacks a valid {field}.", e.Message);
    }

    [Theory]
    [InlineData("""{"schemaVersion":3,"document":{}}""", "schemaVersion 3")]
    [InlineData("""{"schemaVersion":1,"document":{}}""", "no valid schemaVersion")] // the shape before the page judgment
    [InlineData("""{"document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":"2","document":{}}""", "no valid schemaVersion")]
    [InlineData("""{"schemaVersion":2}""", "lacks a valid document")]
    [InlineData("""{"schemaVersion":2,"document":{"url":"x"}}""", "lacks a valid pageId")]
    [InlineData("""{"schemaVersion":2,"document":{"pageId":"QZMARK7","url":"x","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""", "another page than the one asked for")]
    [InlineData("""{"schemaVersion":2,"document":{"pageId":"0000000000000000000000000000000000000000000000000000000000000000","url":"x","status":"PENDING","requestedAt":"2026-12-05T00:00:00+00:00"}}""", "another page than the one asked for")]
    public async Task An_answer_of_another_schema_or_page_is_refused(string answer, string message)
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Replying(HttpStatusCode.OK, answer)).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    // readUrls answers 200 with the receipt of every URL sent: another success, another number of entries, a rule for a URL
    // the bank sent canonical, a null entry, a receipt of another page or URL, a receipt lacking a field it must have, or one
    // holding more (the page's text: a receipt is never the page) is refused.
    [Theory]
    [InlineData(HttpStatusCode.Accepted, "page", "The platform answered readUrls with 202; the contract answers 200.")]
    [InlineData(HttpStatusCode.OK, "two", "The platform answered readUrls for another number of pages than asked.")]
    [InlineData(HttpStatusCode.OK, "rule", "The platform answered a rule for a URL sent canonical.")]
    [InlineData(HttpStatusCode.OK, "null", "The platform's document lacks a valid receipt.")]
    [InlineData(HttpStatusCode.OK, "other", "The platform answered with another page than the one asked for.")]
    [InlineData(HttpStatusCode.OK, "url", "The platform's document lacks a valid url.")]
    [InlineData(HttpStatusCode.OK, "fetched", "The platform's document lacks a valid fetchedAt.")]
    [InlineData(HttpStatusCode.OK, "problem", "The platform's document lacks a valid problem.")]
    [InlineData(HttpStatusCode.OK, "text", "The platform's answer is not the readUrls JSON (at $.pages[0].receipt.text).")]
    public async Task A_readUrls_answer_not_the_contract_s_is_refused(HttpStatusCode status, string entries, string message)
    {
        var body = entries switch
        {
            "page" => Receipts(PendingReceipt),
            "two" => Receipts(PendingReceipt, PendingReceipt),
            "rule" => """{"schemaVersion":2,"pages":[{"rule":"not http or https"}]}""",
            "null" => """{"schemaVersion":2,"pages":[null]}""",
            "other" => Receipts(PendingReceipt.Replace(PageId.ToString(), new string('f', 64), StringComparison.Ordinal)),
            "url" => Receipts(PendingReceipt.Replace("case/7", "case/8", StringComparison.Ordinal)),
            "fetched" => Receipts(PendingReceipt.Replace("PENDING", "READ", StringComparison.Ordinal)),
            "problem" => Receipts(PendingReceipt.Replace("\"PENDING\"", "\"FAILED\",\"fetchedAt\":\"2026-12-05T00:00:00+00:00\"", StringComparison.Ordinal)),
            _ => Receipts(PendingReceipt.Replace("}", ",\"text\":\"被告張文華\"}", StringComparison.Ordinal)),
        };
        var platform = PlatformStub.Replying(status, body);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => Client(platform).SubmitOneAsync(Url, transient: false, TestContext.Current.CancellationToken));

        Assert.Equal(message, e.Message);
    }

    private const string Wang = """{"name":"張文華","kind":"PERSON"}""";

    // A page judgment as PageJudgments.JudgeAsync gives it is taken as it is (external-sources.md#page-judgment).
    [Theory]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang}],"version":"m:0123456789ab"}""", PageJudgmentStatus.Judged, PageCategory.Crime, PageTier.Key, 1)]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":true,"tier":"KEY","parties":[]}""", PageJudgmentStatus.Judged, PageCategory.ScamClaim, PageTier.Key, 0)]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":false,"tier":"REFERENCE","parties":[{wang}]}""", PageJudgmentStatus.Judged, PageCategory.ScamClaim, PageTier.Reference, 1)]
    [InlineData("""{"status":"JUDGED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[]}""", PageJudgmentStatus.Judged, PageCategory.None, PageTier.NotNegative, 0)]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":"m:0123456789ab"}""", PageJudgmentStatus.Unanswered, null, null, 0)]
    public async Task A_page_judgment_the_judgment_can_give_is_taken(string judgment, PageJudgmentStatus status, PageCategory? category, PageTier? tier, int parties)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document["judgment"] = WithVersion(judgment.Replace("{wang}", Wang, StringComparison.Ordinal));

        var page = await Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken);

        Assert.Equal((status, category, tier, parties), (page!.Judgment!.Status, page.Judgment.Category, page.Judgment.Tier, page.Judgment.Parties.Count));
    }

    // A judgment always comes from a judge with a version: a row that names none gets one, so it shows the rule it is for.
    private static JsonObject WithVersion(string judgment)
    {
        var node = JsonNode.Parse(judgment)!.AsObject();
        if (!node.ContainsKey("version")) node["version"] = "m:0123456789ab";
        return node;
    }

    // One row a rule: a judgment the judgment cannot have given refuses the whole answer, named by its path.
    [Theory]
    [InlineData("""{"status":"MAYBE","organised":false,"parties":[]}""", "judgment.status")]
    [InlineData("""{"organised":false,"parties":[]}""", "judgment.status")]
    [InlineData("""{"status":"JUDGED","organised":false,"tier":"KEY","parties":[]}""", "judgment.category")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"parties":[]}""", "judgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"REFERENCE","parties":[]}""", "judgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":true,"tier":"REFERENCE","parties":[]}""", "judgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":true,"tier":"KEY","parties":[]}""", "judgment.organised")]
    [InlineData("""{"status":"JUDGED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[{wang}]}""", "judgment.parties")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang31}]}""", "judgment.parties")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":" ","kind":"PERSON"}]}""", "judgment.parties[0].name")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{"name":"李四","kind":"PERSON"}]}""", "judgment.parties[1].name")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":"張文華","kind":"COMPANY"}]}""", "judgment.parties[0].kind")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":"張文華"}]}""", "judgment.parties[0].kind")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[null]}""", "judgment.parties[0]")]
    [InlineData("""{"status":"UNANSWERED","category":"CRIME","organised":false,"parties":[]}""", "$.document.judgment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"tier":"KEY","parties":[]}""", "$.document.judgment")]
    [InlineData("""{"status":"UNANSWERED","organised":true,"parties":[]}""", "$.document.judgment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[{wang}]}""", "$.document.judgment")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[],"version":null}""", "judgment.version")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[],"version":" "}""", "judgment.version")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":""}""", "judgment.version")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":"{long}"}""", "judgment.version")]
    public async Task A_page_judgment_the_judgment_cannot_give_refuses_the_answer(string judgment, string at)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document["judgment"] = WithVersion(judgment.Replace("{wang31}", string.Join(",", Enumerable.Repeat(Wang, 31)), StringComparison.Ordinal)
            .Replace("{wang}", Wang, StringComparison.Ordinal).Replace("{long}", new string('v', 201), StringComparison.Ordinal));

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Contains(at, e.Message, StringComparison.Ordinal);
    }

    // A party given twice (same name and kind) is refused; the same name of another kind is two parties.
    [Theory]
    [InlineData("PERSON", "The platform's document holds no valid value at $.document.judgment.parties[1].")]
    [InlineData("FIRM", null)]
    public async Task A_party_given_twice_refuses_the_answer(string secondKind, string? message)
    {
        var document = JsonNode.Parse(ReadPage())!.AsObject();
        document["judgment"] = WithVersion($$"""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{{Wang}},{"name":"張文華","kind":"{{secondKind}}"}]}""");
        var client = Client(PlatformStub.Page(PageId, document.ToJsonString()));

        if (message is null) Assert.Equal(2, (await client.GetAsync(PageId, TestContext.Current.CancellationToken))!.Judgment!.Parties.Count);
        else Assert.Equal(message, (await Assert.ThrowsAsync<InvalidDataException>(() => client.GetAsync(PageId, TestContext.Current.CancellationToken))).Message);
    }

    [Fact]
    public async Task A_page_judgment_on_a_page_not_read_refuses_the_answer()
    {
        var document = JsonNode.Parse($$"""{"pageId":"{{PageId}}","url":"{{Url}}","status":"REFUSED","requestedAt":"2026-12-05T00:00:00+00:00","fetchedAt":"2026-12-05T00:00:00+00:00","problem":"ROBOTS_DISALLOWED"}""")!.AsObject();
        document["judgment"] = WithVersion("""{"status":"UNANSWERED","organised":false,"parties":[]}""");

        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            Client(PlatformStub.Page(PageId, document.ToJsonString())).GetAsync(PageId, TestContext.Current.CancellationToken));

        Assert.Equal("The platform's document holds no valid value at $.document.judgment.", e.Message);
    }
}
