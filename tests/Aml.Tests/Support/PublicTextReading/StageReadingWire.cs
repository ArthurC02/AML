using System.Net;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests;

internal static class StageReadingWire
{
    internal static readonly TimeSpan Allowed = TimeSpan.FromSeconds(120);
    internal static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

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

    internal static string Answer(string row = Row, string digest = Digest) =>
        $$"""{"schemaVersion":2,"readings":[{{Row}},{{row}}],"digests":[[{{NoDigest}},{{NoDigest}}],[{{digest}}]]}""";

    internal static PlatformNewsStageReadings Client(PlatformStub platform, TimeProvider? clock = null, Action<int, int?, TimeSpan>? observe = null) =>
        new(new(PlatformStub.Client(platform), Allowed, clock ?? new ManualTimeProvider(T0)), PlatformStub.KnownCode, observe);

    internal static Task<IReadOnlyDictionary<string, NewsReading>> AskAsync(this PlatformNewsStageReadings client, params NewsStageRequest[] requests) =>
        client.ReadAsync(requests.Length == 0 ? Requests : requests, AsOf, TestContext.Current.CancellationToken);

    internal static Task<IReadOnlyDictionary<string, NewsReading>> AskAsync(string answer, params NewsStageRequest[] requests) =>
        Client(PlatformStub.Replying(HttpStatusCode.OK, answer)).AskAsync(requests);

    internal static async Task RefusedAsync(string answer, string message) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<PlatformUnavailableException>(() => AskAsync(answer))).Message, StringComparison.Ordinal);
}
