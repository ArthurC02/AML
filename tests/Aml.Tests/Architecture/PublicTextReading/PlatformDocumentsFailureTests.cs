using System.Net;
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

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The bank side's client of readUrls, getDocument and getDocuments (platform-contract.md) on failure:
/// the errors mapped as readText's, an answer that is not JSON or not NDJSON, and a page text over what readText reads
/// refusing the whole answer.
/// </summary>
[Architecture(typeof(PlatformDocuments))]
public class PlatformDocumentsFailureTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly PageId PageId = PageId.Of(Url);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The last line of a getDocuments answer, naming the ids still pending.</summary>
    private static string End(params string[] pending) =>
        $$"""{"schemaVersion":2,"end":true,"complete":{{(pending.Length == 0 ? "true" : "false")}},"pending":[{{string.Join(',', pending.Select(p => $"\"{p}\""))}}]}""";

    private static PlatformDocuments Client(PlatformStub platform, Action<string, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    private static readonly string Hash = new('a', 64);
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

    // A page text one character over what readText reads (ReadTextItem.MaxTextLength) refuses the whole answer.
    [Fact]
    public async Task A_read_page_whose_text_is_over_what_readText_reads_refuses_the_answer()
    {
        var document = RichPage();
        document["text"] = new string('字', ReadTextItem.MaxTextLength + 1);

        var e = await Assert.ThrowsAsync<InvalidDataException>(() => GetRich(document));

        Assert.Contains("$.document.text", e.Message, StringComparison.Ordinal);
    }

    // A page read when getDocument answered and queued again (its URL submitted by another, a day on) before its text was asked for.
    [Fact]
    public async Task A_page_queued_again_between_its_status_and_its_text_is_the_platform_unavailable()
    {
        var document = RichPage().ToJsonString();
        var platform = new PlatformStub(r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = r.Method == HttpMethod.Get ? new StringContent($$"""{"schemaVersion":2,"document":{{document}}}""", System.Text.Encoding.UTF8, "application/json")
                : new StringContent(End(PageId.ToString()) + "\n", System.Text.Encoding.UTF8, GetDocumentsRequest.MediaType),
        });

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).GetAsync(PageId, TestContext.Current.CancellationToken));
    }

    // The streamed answer maps a refused identity as the other calls do: unavailable, retried.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_getDocuments_that_refuses_this_host_s_identity_is_unavailability(HttpStatusCode status)
    {
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(async () => await Client(PlatformStub.Replying(status)).GetAllAsync([PageId], TimeSpan.Zero, ct).ToListAsync(ct));

        Assert.Equal($"The platform refused this host's identity with {(int)status}.", e.Message);
    }

    // A success that is not a stream of lines did not come from the platform: unavailable.
    [Fact]
    public async Task A_getDocuments_answer_that_is_not_ndjson_is_unavailability()
    {
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(async () =>
            await Client(PlatformStub.Replying(HttpStatusCode.OK, End(), "application/json")).GetAllAsync([PageId], TimeSpan.Zero, ct).ToListAsync(ct));

        Assert.Equal("Something other than the platform answered: the answer is not application/x-ndjson.", e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, false, "The platform answered 500.")]
    [InlineData(HttpStatusCode.ServiceUnavailable, true, "The platform answered 503.")]
    public async Task A_server_error_is_the_platform_unavailable_on_both_operations(HttpStatusCode status, bool get, string message)
    {
        var client = Client(PlatformStub.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => get ? client.GetAsync(PageId, ct) : client.SubmitOneAsync(Url, transient: false, ct));

        Assert.Equal(message, e.Message);
    }

    [Fact]
    public async Task A_200_that_is_not_JSON_is_the_platform_unavailable_and_an_unreachable_platform_too()
    {
        var ct = TestContext.Current.CancellationToken;
        var proxy = Client(PlatformStub.Replying(HttpStatusCode.OK, "<html>Proxy</html>", "text/html"));
        var down = Client(new PlatformStub(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")));

        Assert.EndsWith("the answer is not JSON.", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => proxy.GetAsync(PageId, ct))).Message, StringComparison.Ordinal);
        Assert.Equal("The platform could not be reached (ConnectionError).", (await Assert.ThrowsAsync<PlatformUnavailableException>(() => down.SubmitOneAsync(Url, transient: false, ct))).Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    [InlineData(HttpStatusCode.TemporaryRedirect, true)]
    public async Task A_refused_request_is_a_defect_of_the_client_and_404_on_readUrls_is_one(HttpStatusCode status, bool get)
    {
        var client = Client(PlatformStub.Replying(status));
        var ct = TestContext.Current.CancellationToken;

        var e = await Assert.ThrowsAsync<PlatformRequestRejectedException>(() => get ? client.GetAsync(PageId, ct) : client.SubmitOneAsync(Url, transient: false, ct));

        Assert.Equal($"The platform refused the request with {(int)status}.", e.Message);
    }
}
