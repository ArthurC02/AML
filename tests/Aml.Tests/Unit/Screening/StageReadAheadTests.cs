using System.Net;
using System.Text.Json;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Models;
using Aml.Services.PublicTextReading;

namespace Aml.Tests.Unit.Screening;

/// <summary>The language model's answers read ahead of an analysis (BudgetedStageReader.ReadAheadSessionAsync).</summary>
public class StageReadAheadTests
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

    /// <summary>A question the analysis asks that was not read ahead (other text, other names, or once more) is a missing
    /// answer, and the model is not called for it.</summary>
    [Fact]
    public async Task A_question_not_read_ahead_is_a_missing_answer_and_no_call()
    {
        var calls = 0;
        Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan limit, CancellationToken ct)
        {
            calls++;
            return Task.FromResult<StageAnswer?>(new(LegalStage.Indicted));
        }
        var llm = new BudgetedStageReader("llm", (_, _, _) => throw new InvalidOperationException("not called"), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ReadAsync);

        var reader = await ReadAheadAsync(llm, [(News, ["張文華"])], TimeProvider.System, null, TestContext.Current.CancellationToken);

        Assert.Equal("llm", reader.Name);
        Assert.Null(reader.Read(News + "另案。", ["張文華"]));
        Assert.Null(reader.Read(News, ["張男"]));
        Assert.Equal(new StageAnswer(LegalStage.Indicted), reader.Read(News, ["張文華"]));
        Assert.Null(reader.Read(News, ["張文華"]));
        Assert.Equal(1, calls);
    }

    /// <summary>Questions whose names would join to the same string (one name holding the separator, or the same characters
    /// split differently) are told apart.</summary>
    [Fact]
    public async Task Questions_with_names_that_join_alike_get_their_own_answers()
    {
        static Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan limit, CancellationToken ct) =>
            Task.FromResult<StageAnswer?>(new(names.Count == 1 ? LegalStage.Indicted : LegalStage.Convicted, string.Join('|', names)));
        var llm = new BudgetedStageReader("llm", (_, _, _) => null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), ReadAsync);
        (string, IReadOnlyList<string>)[] questions = [(News, ["張\u001f文華"]), (News, ["張", "文華"]), (News, ["張文", "華"])];

        var reader = await ReadAheadAsync(llm, questions, TimeProvider.System, null, TestContext.Current.CancellationToken);

        Assert.Equal(new StageAnswer(LegalStage.Convicted, "張文|華"), reader.Read(News, ["張文", "華"]));
        Assert.Equal(new StageAnswer(LegalStage.Convicted, "張|文華"), reader.Read(News, ["張", "文華"]));
        Assert.Equal(new StageAnswer(LegalStage.Indicted, "張\u001f文華"), reader.Read(News, ["張\u001f文華"]));
    }

    private static async Task<IStageReader> ReadAheadAsync(BudgetedStageReader llm, IReadOnlyList<(string Text, IReadOnlyList<string> Names)> questions,
        TimeProvider clock, StageCallObserver? observe, CancellationToken ct) =>
        (await llm.ReadAheadSessionAsync(questions, clock, observe, ct)).Answers.Replay();
}
