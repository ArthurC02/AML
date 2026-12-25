using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Cases;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class StageVoteApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private sealed class Model(string name, string answer) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) => answer switch
        {
            "null" => null,
            "throw" => throw new InvalidOperationException("model failed"),
            _ => new(Enum.Parse<LegalStage>(answer, ignoreCase: true)),
        };
    }

    private sealed class StageReaderLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string? Reader, string? Failure)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => categoryName == typeof(Hosting.PublicTextReading.LoggingStageReader).FullName ? this : NullLogger.Instance;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToDictionary(f => f.Key, f => f.Value) ?? [];
            Entries.Enqueue((logLevel, fields.GetValueOrDefault("Reader") as string, fields.GetValueOrDefault("Failure") as string));
        }
        public void Dispose() { }
    }

    private static readonly HashSet<string> CodeProperties =
    [
        "reasonCodes", "pairReasonCodes", "reasonCode", "hardConflict", "detail", "difference", "legalStage", "legalStageBasis", "basis", "stage",
        "riskCategories", "offenceCategories", "findings", "dataQualityFindings", "usedFor", "pendingChecks", "pepType",
    ];

    [Theory]
    [InlineData("INDICTED", "INDICTED", "INDICTED", "STAGE_VOTE_UNANIMOUS", "", "rules:INDICTED,classifier:INDICTED,llm:INDICTED")]
    [InlineData("CONVICTED", "null", "UNKNOWN", "-", "STAGE_READERS_DISAGREE,STAGE_READER_NO_ANSWER", "rules:INDICTED,classifier:CONVICTED,llm:-")]
    [InlineData("throw", "CONVICTED", "UNKNOWN", "-", "STAGE_READERS_DISAGREE,STAGE_READER_NO_ANSWER", "rules:INDICTED,classifier:-,llm:CONVICTED")]
    public async Task The_stage_models_vote_with_the_rules_and_leave_identity_alone(string classifier, string llm, string stage, string basis, string reasons, string readers)
    {
        var ct = TestContext.Current.CancellationToken;
        var log = new StageReaderLog();
        await using var host = api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton<ILoggerProvider>(log);
            s.AddSingleton<IStageReader>(new Model("classifier", classifier));
            s.AddSingleton<IStageReader>(new Model("llm", llm));
        }));
        using var client = host.CreateClient();
        var form = new MultipartFormDataContent { { new StringContent($"subject-vote-{classifier}-{llm}"), "subjectRef" }, { new StringContent("evt-vote"), "triggerEventId" } };
        foreach (var (name, text) in GoldenCaseFiles.Read("GC-12")) form.Add(new StringContent(text), "files", name);

        using var created = await client.PostAsync("/api/v1/cases", form, ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var caseId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("caseId").GetString();
        var revision = await client.GetFromJsonAsync<JsonElement>($"/api/v1/cases/{caseId}/revisions/1", ct);
        var hit = Assert.Single(revision.GetProperty("result").GetProperty("hits").EnumerateArray());
        var c = Assert.Single(hit.GetProperty("conditions").EnumerateArray());

        Assert.Equal(("ADVERSE_MEDIA", "HIT", stage, basis), (c.GetProperty("type").GetString(), c.GetProperty("status").GetString(), c.GetProperty("legalStage").GetString(), c.TryGetProperty("legalStageBasis", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : "-"));
        Assert.Equal(reasons.Length == 0 ? [] : reasons.Split(','), c.GetProperty("reasonCodes").EnumerateArray().Select(r => r.GetString()));
        var stageReaders = c.GetProperty("stageReaders").EnumerateArray().ToList();
        Assert.Equal(readers.Split(','), stageReaders.Select(r => $"{r.GetProperty("reader").GetString()}:{(r.TryGetProperty("stage", out var s) ? s.GetString() : "-")}"));
        Assert.Equal("STAGE_KEYWORD", stageReaders[0].GetProperty("basis").GetString());

        Assert.Equal(
            new[] { ("classifier", classifier), ("llm", llm) }.Where(m => m.Item2 is "null" or "throw")
                .Select(m => (LogLevel.Warning, (string?)m.Item1, (string?)(m.Item2 == "null" ? "no answer" : nameof(InvalidOperationException)))),
            log.Entries);

        Assert.Equal(("REVIEW", 6, "REVIEW", "LOW", "SUBJECT_KEY_DATA_MISSING", "GENDER"),
            (hit.GetProperty("identity").GetProperty("decision").GetString(), hit.GetProperty("identity").GetProperty("stage3Row").GetInt32(),
                hit.GetProperty("pairResult").GetString(), hit.GetProperty("reviewPriority").GetString(),
                Joined(hit.GetProperty("pairReasonCodes")), Joined(hit.GetProperty("identity").GetProperty("missingKeyFields"))));
        static string Joined(JsonElement codes) => string.Join(',', codes.EnumerateArray().Select(x => x.GetString()));

        var codes = Codes(revision).Select(Core.Cases.Codes.CodeCatalog.Key).Distinct().ToList();
        if (basis != "-") Assert.Contains(basis, codes);
        foreach (var code in codes)
        {
            using var entry = await client.GetAsync("/api/v1/codes/" + Uri.EscapeDataString(code), ct);
            Assert.True(entry.StatusCode == HttpStatusCode.OK, $"{code} is not in /api/v1/codes");
        }
    }

    private static IEnumerable<string> Codes(JsonElement e, string? property = null) => e.ValueKind switch
    {
        JsonValueKind.Object => e.EnumerateObject().SelectMany(p => Codes(p.Value, p.Name)),
        JsonValueKind.Array => e.EnumerateArray().SelectMany(x => Codes(x, property)),
        JsonValueKind.String when property is not null && CodeProperties.Contains(property) => e.GetString()!.Split('；'),
        _ => [],
    };
}
