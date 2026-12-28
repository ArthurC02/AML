using System.Net;
using System.Text.Json;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Llm;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(StageModels), typeof(StageModelCalls))]
public sealed class StageModelsTests
{
    private const string News = "臺北地檢署今日依詐欺罪嫌起訴張文華。";

    private readonly ManualTimeProvider _clock = new(DateTimeOffset.UnixEpoch);
    private readonly List<(string Reader, string Failure, double Milliseconds)> _missing = [];

    private Task<IReadOnlyList<PersonNews>> AskAsync(IStageReader model, CancellationToken ct, int texts = 1) =>
        new StageModels([model], _clock, (reader, failure, elapsed) => _missing.Add((reader, failure, elapsed.TotalMilliseconds)))
            .AnswerAsync([new(Enumerable.Repeat(News, texts), ["張文華"])], ct);

    private FakeStageReader Script(params string[] steps)
    {
        var next = 0;
        return FakeStageReader.Llm(_ =>
        {
            _clock.Advance(TimeSpan.FromMilliseconds(1500));
            return steps[next++] switch
            {
                "answer" => Task.FromResult<StageAnswer?>(new(LegalStage.Indicted)),
                "none" => Task.FromResult<StageAnswer?>(null),
                "timeout" => throw new TimeoutException("request was: " + News),
                _ => throw new HttpRequestException("refused"),
            };
        });
    }

    [Fact]
    public async Task A_missing_answer_stays_missing_and_is_observed_and_counted_by_reader_and_kind_only()
    {
        using var calls = new FlowMeasurements("aml.stage.reader.calls");

        var answered = await AskAsync(Script("answer", "none", "timeout", "refused"), TestContext.Current.CancellationToken, texts: 4);

        Assert.Equal([LegalStage.Indicted, null, null, null], answered[0].Answers.Select(a => Assert.Single(a).Stage));
        Assert.Equal([("llm", "no answer", 1500), ("llm", "TimeoutException", 1500), ("llm", "HttpRequestException", 1500)], _missing);
        Assert.Equal([(1L, "ANSWERED"), (1L, "no answer"), (1L, "TimeoutException"), (1L, "HttpRequestException")], calls.Seen.Select(m => (m.Value, (string)m.Tags["outcome"]!)));
        Assert.All(calls.Seen, m => Assert.Equal([("outcome", true), ("reader", false)], m.Tags.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => (t.Key, (string)t.Value! != "llm"))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancelled_caller_is_neither_a_missing_answer_nor_counted_and_no_further_call_starts(bool throws)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var calls = new FlowMeasurements("aml.stage.reader.calls");
        var model = FakeStageReader.Llm(async _ =>
        {
            await cts.CancelAsync();
            return throws ? throw new TaskCanceledException() : null;
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => AskAsync(model, cts.Token, texts: 2));

        Assert.Equal((1, 0, 0), (model.Calls.Count, _missing.Count, calls.Seen.Count));
    }

    [Fact]
    public async Task A_call_gets_what_is_left_of_the_budget_and_a_spent_one_asks_nothing()
    {
        var model = FakeStageReader.Llm(call =>
        {
            _clock.Advance(call.Timeout);
            return Task.FromResult<StageAnswer?>(new(LegalStage.Indicted));
        });

        var answered = await AskAsync(model, TestContext.Current.CancellationToken, texts: 3);

        Assert.Equal([60, 30], model.Calls.Select(c => c.Timeout.TotalSeconds));
        Assert.Equal([LegalStage.Indicted, LegalStage.Indicted, null], answered[0].Answers.Select(a => Assert.Single(a).Stage));
        Assert.Equal(("llm", nameof(StageBudgetSpentException), 0), Assert.Single(_missing));
    }

    private sealed class Gated(Task gate) : HttpMessageHandler
    {
        private int _waiting;

        public int Waiting => Volatile.Read(ref _waiting);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _waiting);
            await gate.WaitAsync(cancellationToken);
            var content = """{"persons":[{"id":"1","stage":"INDICTED","quote":""}]}""";
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { role = "assistant", content } } } })) };
        }
    }

    [Fact]
    public async Task The_two_texts_of_each_of_thirty_two_analyses_wait_at_once_from_one_thread()
    {
        var gate = new TaskCompletionSource();
        var server = new Gated(gate.Task);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var llm = new LlmStageReader(new LlmChat(http, "gemma4") { Turns = new(64) }, FakeStageReader.LlmLimits);

        var pending = Enumerable.Range(0, 32).Select(_ => AskAsync(llm, TestContext.Current.CancellationToken, texts: 2)).ToList();

        Assert.Equal((64, 0), (server.Waiting, pending.Count(t => t.IsCompleted)));
        gate.SetResult();
        Assert.All(await Task.WhenAll(pending), news => Assert.Equal([LegalStage.Indicted, LegalStage.Indicted], news[0].Answers.Select(a => Assert.Single(a).Stage)));
    }
}
