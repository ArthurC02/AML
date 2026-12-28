using System.Net;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests;

internal static class StageReadingWire
{
    internal static readonly TimeSpan Allowed = TimeSpan.FromSeconds(120);
    internal static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    internal static readonly DateOnly AsOf = new(2026, 12, 5);

    internal static readonly NewsStageRequest[] Requests =
    [
        new("P-2", ["Prosecutors indicted Chang Wen-hua.", "A court heard the case."], ["Chang Wen-hua"]),
        new("P-1", ["Chang Wen-hua was convicted."], ["Chang Wen-hua", "CHANG WEN HUA"]),
    ];

    internal const string Readers = """[{"reader":"rules","stage":"CONVICTED"},{"reader":"llm"}]""";
    internal const string Row = $$$"""{"stage":"CONVICTED","basis":"STAGE_KEYWORD","reasonCodes":["STAGE_READERS_DISAGREE"],"stageReaders":{{{Readers}}},"relevance":{"datelineStatesJurisdiction":true,"mentionsPredicateOffence":true,"namedInNonPredicateConduct":false}}""";
    internal const string NoDigest = """{"people":[],"events":[]}""";

    internal const string Digest = """{"people":[{"name":"Chang Wen-hua","match":"PROFILE_NAME","roles":[],"party":"SUSPECT","mentions":1,"identifiers":[{"kind":"GENDER","text":"男"}]}]"""
        + ""","events":[{"type":"CONVICTION","certainty":"STATED","source":"MEDIA","actor":"Chang Wen-hua","actorMatch":"PROFILE_NAME","dateValue":{"year":2026,"month":5},"offences":[],"offenceCategories":[],"final":false,"quote":"Chang Wen-hua was…"}]"""
        + ""","model":{"version":"ner:test ev:test","entities":[{"name":"Chang Wen-hua","otherForms":[],"organisation":false,"profileName":true,"mentions":1,"events":[{"type":"CONVICTION","certainty":"STATED","probability":0.91,"quote":"Chang Wen-hua was convicted."}],"identifiers":[]}]}}""";

    internal const string End = """{"end":true,"complete":true,"pending":[]}""";

    internal const string First = $$"""{"item":"0","reading":{{Row}},"digests":[{{NoDigest}},{{NoDigest}}]}""";

    internal static string Line(int item, string row, params string[] digests) => $$"""{"item":"{{item}}","reading":{{row}},"digests":[{{string.Join(',', digests)}}]}""";

    internal static string Problem(int item, string problem) => $$"""{"item":"{{item}}","problem":"{{problem}}"}""";

    internal static string Lines(params string[] lines) => string.Concat(lines.Select(line => line + "\n"));

    internal static string Answer(string row = Row, string digest = Digest) => Lines(First, Line(1, row, digest), End);

    internal static HttpResponseMessage Streamed(string answer) => new(HttpStatusCode.OK) { Content = new StringContent(answer, System.Text.Encoding.UTF8, GetDocumentsRequest.MediaType) };

    internal static PlatformStub Answering(params string[] answers)
    {
        var next = 0;
        return new(_ => Streamed(answers[next++]));
    }

    internal static PlatformNewsStageReadings Client(HttpMessageHandler platform, TimeProvider? clock = null, Action<int, int?, TimeSpan>? observe = null) =>
        new(new(new HttpClient(platform) { BaseAddress = new Uri("http://platform.test/") }, Allowed, clock ?? new ManualTimeProvider(T0)), PlatformStub.KnownCode, observe);

    internal static Task<Dictionary<string, NewsReading>> AllAsync(this IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> read) =>
        read.ToDictionaryAsync(r => r.ReadingKey, r => r.Reading, cancellationToken: TestContext.Current.CancellationToken).AsTask();

    internal static IAsyncEnumerable<(string ReadingKey, NewsReading Reading)> Each(this IReadOnlyList<NewsStageRequest> requests, Func<NewsStageRequest, NewsReading> read) =>
        requests.Select(r => (r.ReadingKey, read(r))).ToAsyncEnumerable();

    internal static Task<Dictionary<string, NewsReading>> AskAsync(this PlatformNewsStageReadings client, params NewsStageRequest[] requests) =>
        client.ReadAsync(requests.Length == 0 ? Requests : requests, AsOf, TestContext.Current.CancellationToken).AllAsync();

    internal static Task<Dictionary<string, NewsReading>> AskAsync(string answer, params NewsStageRequest[] requests) => Client(Answering(answer)).AskAsync(requests);

    internal static StringContent Body(params (string[] Texts, string[] Names)[] items) =>
        DocumentsPlatform.Json(new { items = items.Select(i => new { texts = i.Texts.Select(text => new { text }), names = i.Names }) });

    internal static async Task<JsonNode[]> ReadTextAsync(HttpClient client, HttpContent body, CancellationToken ct)
    {
        using var answer = await client.PostAsync("/v1/readings", body, ct);
        Assert.Equal((HttpStatusCode.OK, GetDocumentsRequest.MediaType), (answer.StatusCode, answer.Content.Headers.ContentType?.MediaType));
        var lines = await DocumentsPlatform.Lines(answer, ct);
        Assert.Equal(End, lines[^1].ToJsonString());
        return [.. lines.Where(line => line["item"] is not null).OrderBy(line => (string?)line["item"], StringComparer.Ordinal)];
    }

    internal static async Task RefusedAsync(string answer, string message) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<PlatformUnavailableException>(() => AskAsync(answer))).Message, StringComparison.Ordinal);
}
