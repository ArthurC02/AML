using System.Net;
using System.Net.Http.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.GoogleCloud;
using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class PersonalDataBoundaryTests : IDisposable
{
    public void Dispose() => _log.Dispose();

    private static readonly string[] BodyPaths =
    [
        "urls", "urls[]", "documentIds", "documentIds[]", "includeText", "asOf", "items", "items[]", "items[].names", "items[].names[]",
        "items[].texts", "items[].texts[]", "items[].texts[].text", "items[].texts[].documentId", "items[].texts[].textHash",
    ];

    private static readonly string[] Headers = ["Accept: application/json", "Content-Type: application/json; charset=utf-8"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly SentRequests _sent = new();
    private readonly EveryLog _log = new();

    private WebApplicationFactory<Program> Split(ApiHost bank, PlatformHost platform) => bank.OnPlatform(platform.Server.CreateHandler(), ("Logging:LogLevel:Default", "Trace"), ("Batch:RetryDelay", "00:00:00.050"))
        .With(s => s.AddSingleton<ILoggerProvider>(_log).ConfigureHttpClientDefaults(c => c.AddHttpMessageHandler(_sent.Handler)));

    private void AssertNamesNobody(string caseId)
    {
        Assert.NotEmpty(_log.Entries);
        Assert.All(MarkedCustomer.Markers(caseId), marker =>
        {
            Assert.DoesNotContain(_sent.All, s => s.HeadNames(marker) || s.BodyNames(marker));
            Assert.DoesNotContain(_log.Entries, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task No_customer_or_related_party_field_leaves_the_bank_or_reaches_its_log(bool relatedParty)
    {
        const string url = "https://news.example.test/boundary/1";
        await using var platform = new PlatformHost(s => s.AddSite(ArticleSite.Of(ArticleSite.Indicted("林志強"))));
        await using var bank = new ApiHost();
        await using var split = Split(bank, platform);
        using var client = split.CreateClient();
        AssertReadsNothingItself(split.Services);

        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", MarkedCustomer.Case(relatedParty, [url]), Ct));
        await client.FinishedCaseAsync(caseId);
        await client.PostAsync($"/api/v1/cases/{caseId}/analyses", ApiCalls.Form(MarkedCustomer.Files(relatedParty), ("pageUrls", url)), Ct).JsonAsync(HttpStatusCode.Accepted);
        var revision = (await client.FinishedCaseAsync(caseId)).At("currentRevision")!;

        var sent = _sent.All;
        AssertOnlyTheKnownFields(sent);
        var input = (await split.Services.GetRequiredService<ICaseStore>().LatestInputAsync(new(caseId), Ct))!;
        var analysis = await split.AnalysisAsync(caseId, int.Parse(revision, System.Globalization.CultureInfo.InvariantCulture));
        var publicInputs = PublicInputs(url, DocumentSnapshots.Read(input[DocumentSnapshots.FileName(DocumentId.Of(url))]), analysis);
        Assert.All(sent.SelectMany(s => s.Texts), v => Assert.Contains(v, publicInputs));
        AssertNamesNobody(caseId);
    }

    private static HashSet<string> PublicInputs(string url, DocumentRecord document, AnalysisRecord analysis) =>
    [
        url, document.DocumentId.ToString(), DocumentRecord.TextHash(document.Text!), MarkedCustomer.Files()[$"新聞資訊_{MarkedCustomer.ProfileId}.txt"],
        .. document.Persons!.SelectMany(p => p.Forms.Append(p.Name)),
        .. analysis.Result.Alerts.Where(h => h.Profile.ProfileKey.ToString() == $"DJ:{MarkedCustomer.ProfileId}").SelectMany(h => h.Profile.Names),
        analysis.Lineage!.AsOf.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
    ];

    private static void AssertReadsNothingItself(IServiceProvider services)
    {
        Assert.Null(services.GetService<PoliteFetcher>());
        Assert.Null(services.GetService<IPageAssessor>());
        Assert.Empty(services.GetServices<IStageReader>());
    }

    private static void AssertOnlyTheKnownFields(IReadOnlyCollection<SentRequest> sent)
    {
        Assert.Equal(["POST http://platform.test/v1/documents", "POST http://platform.test/v1/documents/lookup", "POST http://platform.test/v1/readings"],
            sent.Select(s => s.Operation).Distinct().Order(StringComparer.Ordinal));
        Assert.All(sent.SelectMany(s => s.Headers), h => Assert.Contains(h, Headers));
        Assert.Equal(BodyPaths.Order(StringComparer.Ordinal), sent.SelectMany(s => s.Paths).Distinct().Where(path => path != "waitSeconds").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_case_with_urls_through_the_platform_sends_only_the_urls_and_their_document_ids()
    {
        const string url = "https://news.example.test/slow/boundary";
        using var gate = new ManualResetEventSlim();
        await using var platform = new PlatformHost(s => s.AddSite(ArticleSite.Of(gate, ArticleSite.Indicted("林志強"))));
        await using var bank = new ApiHost();
        await using var split = Split(bank, platform);
        using var client = split.CreateClient();

        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", MarkedCustomer.Case(pageUrls: [url]), Ct));
        gate.Set();
        Assert.Equal("2", (await client.FinishedCaseAsync(caseId)).At("currentRevision"));

        var sent = _sent.All;
        Assert.All(sent, s => Assert.StartsWith("http://platform.test/v1/", s.Url, StringComparison.Ordinal));
        Assert.All(sent.SelectMany(s => s.Headers), h => Assert.Contains(h, Headers));
        Assert.Equal($$"""{"urls":["{{url}}"]}""", Assert.Single(sent, s => s.Operation == "POST http://platform.test/v1/documents").Body);
        var ids = $$"""{"documentIds":["{{DocumentId.Of(url)}}"],""";
        Assert.Equal([ids + "\"includeText\":true}", ids + "\"waitSeconds\":30,\"includeText\":true}"], sent.Where(s => s.Url.EndsWith("/documents/lookup", StringComparison.Ordinal)).Select(s => s.Body).Distinct());
        Assert.Empty(sent.SelectMany(s => s.Paths).Except([.. BodyPaths, "waitSeconds"]));
        AssertNamesNobody(caseId);
        Assert.DoesNotContain(_log.Entries, l => l.Contains(url, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_identity_header_holds_the_host_s_token_alone_and_asking_for_it_names_nothing_of_the_case()
    {
        var jwt = TestJwt.Expiring(DateTimeOffset.UtcNow.AddHours(1), "TOKENMARK");
        var asked = new SentRequests();
        await using var platform = new PlatformHost();
        await using var bank = new ApiHost();
        await using var split = bank.With(s =>
        {
            s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).AddHttpMessageHandler(_sent.Handler).ConfigurePrimaryHttpMessageHandler(() => platform.Server.CreateHandler());
            s.AddHttpClient(MetadataTokens.HttpClientName).AddHttpMessageHandler(asked.Handler).ConfigurePrimaryHttpMessageHandler(() => PlatformStub.Replying(HttpStatusCode.OK, jwt, "text/html"));
            s.AddSingleton<ILoggerProvider>(_log);
        }, ("Platform:Url", "https://platform.test"), ("Platform:Audience", "https://platform.test"), ("Logging:LogLevel:Default", "Trace"));
        using var client = split.CreateClient();

        var caseId = await client.AnalysedIdAsync(client.PostAsJsonAsync("/api/v1/cases", MarkedCustomer.Case(), Ct));

        Assert.Equal(["POST https://platform.test/v1/readings"], _sent.All.Select(s => s.Operation));
        Assert.All(_sent.All, s => AssertCarriesTheTokenAlone(s, jwt));
        AssertAsksForThePlatformAlone(asked);
        AssertNamesNobody(caseId);
        Assert.DoesNotContain(_log.Entries, l => l.Contains("TOKENMARK", StringComparison.Ordinal));
    }

    private static void AssertAsksForThePlatformAlone(SentRequests asked)
    {
        var ask = Assert.Single(asked.All);
        Assert.Equal(("http://metadata.google.internal/computeMetadata/v1/instance/service-accounts/default/identity?audience=https://platform.test&format=full", "Metadata-Flavor: Google", ""),
            (ask.Url, Assert.Single(ask.Headers), ask.Body));
    }

    private static void AssertCarriesTheTokenAlone(SentRequest s, string jwt)
    {
        var id = Assert.Single(s.Headers, h => h.StartsWith("X-Request-I", StringComparison.OrdinalIgnoreCase));
        Assert.True(PlatformRequestIds.IsWellFormed(id.Split(": ")[1]), id);
        Assert.Empty(s.Headers.Except([.. Headers, id, $"Authorization: Bearer {jwt}"]));
        Assert.Contains($"Authorization: Bearer {jwt}", s.Headers);
    }
}
