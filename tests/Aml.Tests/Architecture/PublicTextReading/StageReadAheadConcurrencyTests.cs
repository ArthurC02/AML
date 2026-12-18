using System.Net;
using System.Text.Json;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Services.PublicTextReading;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>The language model's answers read ahead of an analysis (BudgetedStageReader.ReadAheadSessionAsync): how many calls wait at once.</summary>
[Architecture(typeof(BudgetedStageReader))]
public class StageReadAheadConcurrencyTests
{
    private const string News = "臺北地檢署今日依詐欺罪嫌起訴張文華。";

    // Answers every call once the gate opens; counts the calls that have reached it.
    private sealed class Gated(Task gate) : HttpMessageHandler
    {
        private int _waiting;

        public int Waiting => Volatile.Read(ref _waiting);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _waiting);
            await gate.WaitAsync(cancellationToken);
            var content = """{"persons":[{"id":"1","stage":"INDICTED","quote":""}]}""";
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { message = new { role = "assistant", content } })) };
        }
    }

    /// <summary>64 analyses' calls pending at once on the test's one thread: none holds a thread while it waits.</summary>
    [Fact]
    public async Task Sixty_four_calls_are_pending_at_once_from_one_thread()
    {
        var gate = new TaskCompletionSource();
        var server = new Gated(gate.Task);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };
        var ollama = new OllamaStageReader(http, "gemma4");
        var llm = new BudgetedStageReader("llm", ollama.Read, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ollama.ReadAsync);
        var ct = TestContext.Current.CancellationToken;

        var pending = Enumerable.Range(0, 64).Select(_ => ReadAheadAsync(llm, [(News, ["張文華"])], TimeProvider.System, null, ct)).ToList();

        Assert.Equal((64, 0), (server.Waiting, pending.Count(t => t.IsCompleted)));
        gate.SetResult();
        foreach (var reader in await Task.WhenAll(pending)) Assert.Equal(new StageAnswer(LegalStage.Indicted), reader.Read(News, ["張文華"]));
    }

    private static async Task<IStageReader> ReadAheadAsync(BudgetedStageReader llm, IReadOnlyList<(string Text, IReadOnlyList<string> Names)> questions,
        TimeProvider clock, StageCallObserver? observe, CancellationToken ct) =>
        (await llm.ReadAheadSessionAsync(questions, clock, observe, ct)).Answers.Replay();
}
