using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Codes;
using Aml.Services.Cases;
using Aml.Services.Ports;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class StageVoteApiTests(ApiHost api) : IClassFixture<ApiHost>
{
    private static FakeStageReader Model(string name, string answer) => new(name, _ => answer switch
    {
        "null" => null,
        "throw" => throw new InvalidOperationException("model failed"),
        _ => new StageAnswer(Enum.Parse<LegalStage>(answer, ignoreCase: true)),
    });

    private sealed class StageReaderLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string? Reader, string? Failure)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => categoryName == typeof(Hosting.PublicTextReading.ReadingLog).FullName ? this : NullLogger.Instance;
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
    [InlineData("CONVICTED", "null", "rules:INDICTED,classifier:CONVICTED,llm:-", "llm no answer")]
    [InlineData("throw", "CONVICTED", "rules:INDICTED,classifier:-,llm:CONVICTED", "classifier InvalidOperationException")]
    public async Task A_stage_model_without_an_answer_is_logged_leaves_the_stage_unknown_and_identity_alone(string classifier, string llm, string readers, string warned)
    {
        var log = new StageReaderLog();
        await using var host = api.With(s => s.AddSingleton<ILoggerProvider>(log)
            .AddSingleton<IStageReader>(Model("classifier", classifier)).AddSingleton<IStageReader>(Model("llm", llm)), ("Batch:MaxAttempts", "1"));
        using var client = host.CreateClient();
        var caseId = await client.AnalysedIdAsync(client.PostAsync("/api/v1/cases", ApiCalls.CaseForm($"subject-vote-{classifier}-{llm}", "evt-vote", GoldenCaseFiles.Read("GC-12")), TestContext.Current.CancellationToken));

        var revision = await client.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/1");

        var alert = Assert.Single(revision.NodeAt("result/alerts")!.AsArray());
        var condition = Assert.Single(alert!["conditions"]!.AsArray());
        Assert.Equal(("ADVERSE_MEDIA", "HIT", "UNKNOWN", null), (condition.At("type"), condition.At("status"), condition.At("legalStage"), condition.At("legalStageBasis")));
        Assert.Equal(["STAGE_READERS_DISAGREE", "STAGE_READER_NO_ANSWER"], condition.Texts("reasonCodes"));
        Assert.Equal(readers, string.Join(',', condition!["stageReaders"]!.AsArray().Select(r => $"{r.At("reader")}:{r.At("stage") ?? "-"}")));
        Assert.Equal("STAGE_KEYWORD", condition.At("stageReaders/0/basis"));
        Assert.Equal([$"Warning {warned}"], log.Entries.Select(e => $"{e.Level} {e.Reader} {e.Failure}"));
        Assert.Equal(("REVIEW", "6", "REVIEW", "LOW"), (alert.At("identity/decision"), alert.At("identity/stage3Row"), alert.At("pairResult"), alert.At("reviewPriority")));
        Assert.Equal(["SUBJECT_KEY_DATA_MISSING"], alert.Texts("pairReasonCodes"));
        Assert.Equal(["GENDER"], alert.Texts("identity/missingKeyFields"));

        foreach (var code in Codes(revision).Select(CodeTable.Key).Distinct()) await client.GetNodeAsync("/api/v1/codes/" + Uri.EscapeDataString(code));
    }

    private static IEnumerable<string> Codes(JsonNode? node, string? property = null) => node switch
    {
        JsonObject o => o.SelectMany(p => Codes(p.Value, p.Key)),
        JsonArray a => a.SelectMany(x => Codes(x, property)),
        JsonValue v when property is not null && CodeProperties.Contains(property) && v.GetValueKind() == JsonValueKind.String => v.GetValue<string>().Split('；'),
        _ => [],
    };
}
