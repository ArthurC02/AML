using System.Net;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Models;
using static Aml.Tests.OllamaStandIn;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>The large language model reader's failures, its time limit and the caller's cancellation, against a stand-in Ollama server (no network).</summary>
[Architecture(typeof(OllamaStageReader))]
public class OllamaStageReaderLimitTests
{
    private static (StageAnswer? Answer, Server Server) Read(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply, string text = "檢方今日起訴張文華。",
        TimeSpan? timeout = null)
    {
        var server = new Server(reply);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434"), Timeout = timeout ?? TimeSpan.FromSeconds(120) };
        return (new OllamaStageReader(http, "gemma4:12b-it-q4_K_M").Read(text, ["張文華", "張男"]), server);
    }

    // Each failure throws its own exception type, which the host logs (LoggingStageReader); the vote takes any as missing.
    [Fact]
    public void A_server_error_a_transport_error_and_a_timeout_each_throw_their_own_type()
    {
        Assert.Throws<HttpRequestException>(() => Read((_, _) => Reply("", HttpStatusCode.InternalServerError)));
        Assert.Throws<HttpRequestException>(() => Read((_, _) => throw new HttpRequestException("refused")));
        Assert.Throws<TimeoutException>(() => Read((_, ct) => Held(ct), timeout: TimeSpan.FromMilliseconds(50)));
    }

    /// <summary>Awaited, a call reads and fails as the synchronous one does; the caller's own cancellation is not a timeout.</summary>
    [Fact]
    public async Task An_awaited_call_answers_and_fails_as_the_synchronous_one_and_a_cancelled_caller_is_not_a_timeout()
    {
        static Task<StageAnswer?> ReadAsync(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply, CancellationToken ct, TimeSpan? limit = null)
        {
            var http = new HttpClient(new Server(reply)) { BaseAddress = new Uri("http://ollama.test:11434") };
            return new OllamaStageReader(http, "gemma4").ReadAsync("檢方今日起訴張文華。", ["張文華"], limit ?? TimeSpan.FromSeconds(120), ct);
        }
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(new StageAnswer(LegalStage.Indicted, "起訴張文華"), await ReadAsync((_, _) => Reply("""{"persons":[{"id":"1","stage":"INDICTED","quote":"起訴張文華"}]}"""), ct));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync((_, _) => Reply("not json"), ct));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReadAsync((_, _) => Reply("", HttpStatusCode.InternalServerError), ct));
        await Assert.ThrowsAsync<TimeoutException>(() => ReadAsync((_, c) => Held(c), ct, TimeSpan.FromMilliseconds(50)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadAsync((_, _) => Reply("{}"), new CancellationToken(canceled: true)));
    }

    /// <summary>A call's own limit (what is left of a Case's budget) cuts off a held answer; an answer within it counts. The
    /// limit runs on a manual clock: nothing here waits on real time but the safety bounds, which only end a hang.</summary>
    [Fact]
    public void A_call_past_its_own_limit_times_out_and_one_within_it_gives_the_stage()
    {
        using var gate = new ManualResetEventSlim();
        using var arrived = new ManualResetEventSlim();
        var server = new Server((_, ct) =>
        {
            arrived.Set();
            WaitHandle.WaitAny([gate.WaitHandle, ct.WaitHandle]);
            ct.ThrowIfCancellationRequested();
            return Reply("""{"persons":[{"id":"1","stage":"INDICTED","quote":""}]}""");
        });
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434"), Timeout = TimeSpan.FromSeconds(120) };
        var clock = new ManualTimeProvider(DateTimeOffset.UnixEpoch);
        var reader = new OllamaStageReader(http, "gemma4:12b-it-q4_K_M", clock);
        try
        {
            // Its own thread, so a loaded thread pool cannot delay the call.
            var held = Task.Factory.StartNew(() => reader.Read("檢方今日起訴張文華。", ["張文華"], TimeSpan.FromSeconds(50)),
                TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.True(arrived.Wait(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken)); // safety bound only
            clock.Advance(TimeSpan.FromSeconds(49));
            Assert.False(held.IsCompleted); // the server holds the answer and the limit has not passed
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.True(((IAsyncResult)held).AsyncWaitHandle.WaitOne(TimeSpan.FromMinutes(1))); // safety bound only
            Assert.IsType<TimeoutException>(held.Exception?.InnerException);
        }
        finally
        {
            gate.Set();
        }
        Assert.Equal(new StageAnswer(LegalStage.Indicted), reader.Read("檢方今日起訴張文華。", ["張文華"], TimeSpan.FromSeconds(120)));
    }
}
