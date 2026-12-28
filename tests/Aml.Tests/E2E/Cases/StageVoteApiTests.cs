using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases.Codes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Cases;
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
        "riskCategories", "offenceCategories", "findings", "dataQualityFindings", "usedFor", "pendingVerifications", "pepType",
    ];

    [Theory]
    [InlineData("INDICTED", "INDICTED", "INDICTED", "STAGE_VOTE_UNANIMOUS", "", "rules:INDICTED,classifier:INDICTED,llm:INDICTED")]
    [InlineData("CONVICTED", "null", "UNKNOWN", null, "STAGE_READERS_DISAGREE,STAGE_READER_NO_ANSWER", "rules:INDICTED,classifier:CONVICTED,llm:-", "llm no answer")]
    [InlineData("throw", "CONVICTED", "UNKNOWN", null, "STAGE_READERS_DISAGREE,STAGE_READER_NO_ANSWER", "rules:INDICTED,classifier:-,llm:CONVICTED", "classifier InvalidOperationException")]
    public async Task The_stage_models_vote_with_the_rules_and_leave_identity_alone(string classifier, string llm, string stage, string? basis, string reasons, string readers, string? warned = null)
    {
        var log = new StageReaderLog();
        await using var host = api.With(s => s.AddSingleton<ILoggerProvider>(log)
            .AddSingleton<IStageReader>(new Model("classifier", classifier)).AddSingleton<IStageReader>(new Model("llm", llm)));
        using var client = host.CreateClient();
        var caseId = await client.PostAsync("/api/v1/cases", ApiCalls.CaseForm($"subject-vote-{classifier}-{llm}", "evt-vote", GoldenCaseFiles.Read("GC-12")), TestContext.Current.CancellationToken).CreatedIdAsync();

        var revision = await client.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/1");

        var alert = Assert.Single(revision.NodeAt("result/alerts")!.AsArray());
        var condition = Assert.Single(alert!["conditions"]!.AsArray());
        Assert.Equal(("ADVERSE_MEDIA", "HIT", stage, basis), (condition.At("type"), condition.At("status"), condition.At("legalStage"), condition.At("legalStageBasis")));
        Assert.Equal(reasons, string.Join(',', condition.Texts("reasonCodes")));
        Assert.Equal(readers, string.Join(',', condition!["stageReaders"]!.AsArray().Select(r => $"{r.At("reader")}:{r.At("stage") ?? "-"}")));
        Assert.Equal("STAGE_KEYWORD", condition.At("stageReaders/0/basis"));
        Assert.Equal(warned is null ? [] : [$"Warning {warned}"], log.Entries.Select(e => $"{e.Level} {e.Reader} {e.Failure}"));
        Assert.Equal(("REVIEW", "6", "REVIEW", "LOW"), (alert.At("identity/decision"), alert.At("identity/stage3Row"), alert.At("pairResult"), alert.At("reviewPriority")));
        Assert.Equal(["SUBJECT_KEY_DATA_MISSING"], alert.Texts("pairReasonCodes"));
        Assert.Equal(["GENDER"], alert.Texts("identity/missingKeyFields"));

        var codes = Codes(revision).Select(CodeCatalog.Key).Distinct().ToList();
        if (basis is not null) Assert.Contains(basis, codes);
        foreach (var code in codes) await client.GetNodeAsync("/api/v1/codes/" + Uri.EscapeDataString(code));
    }

    private static IEnumerable<string> Codes(JsonNode? node, string? property = null) => node switch
    {
        JsonObject o => o.SelectMany(p => Codes(p.Value, p.Key)),
        JsonArray a => a.SelectMany(x => Codes(x, property)),
        JsonValue v when property is not null && CodeProperties.Contains(property) && v.GetValueKind() == JsonValueKind.String => v.GetValue<string>().Split('；'),
        _ => [],
    };
}
