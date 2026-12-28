using System.Net;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Llm;
using Aml.Services.Ports;
using static Aml.Tests.LlmStandIn;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(LlmStageReader))]
public class LlmStageReaderLimitTests
{
    private static async Task<StageAnswer?> ReadAsync(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply, CancellationToken ct, TimeSpan? limit = null)
    {
        using var http = new HttpClient(new Server(reply)) { BaseAddress = new Uri("http://ollama.test:11434/v1") };
        return await new LlmStageReader(new LlmChat(http, "gemma4"), StageLimits.None).ReadAsync("檢方今日起訴張文華。", ["張文華"], limit ?? TimeSpan.FromSeconds(120), ct);
    }

    [Fact]
    public async Task Each_failure_throws_its_own_type_and_a_cancelled_caller_is_not_a_timeout()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<HttpRequestException>(() => ReadAsync((_, _) => Reply("", HttpStatusCode.InternalServerError), ct));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReadAsync((_, _) => throw new HttpRequestException("refused"), ct));
        await Assert.ThrowsAsync<TimeoutException>(() => ReadAsync((_, c) => Held(c), ct, TimeSpan.FromMilliseconds(50)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReadAsync((_, _) => Reply("{}"), new CancellationToken(canceled: true)));
    }

    private static readonly DateTimeOffset T0 = new(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);

    private static HttpResponseMessage Refusal(HttpStatusCode status, int? retryAfter)
    {
        var refusal = new HttpResponseMessage(status);
        if (retryAfter is { } seconds) refusal.Headers.RetryAfter = new(TimeSpan.FromSeconds(seconds));
        return refusal;
    }

    private static async Task<(int Calls, int Seconds, Exception? Failure)> RefusedAsync(int refusals, HttpStatusCode status, int? retryAfter = null)
    {
        var (clock, calls) = (new ManualTimeProvider(T0), 0);
        using var http = new HttpClient(new Server((_, _) => ++calls <= refusals ? Refusal(status, retryAfter) : Reply("""{"persons":[]}"""))) { BaseAddress = new Uri("http://llm.test/v1") };
        var reader = new LlmStageReader(new LlmChat(http, "gemma4") { Clock = clock }, StageLimits.None);
        var failure = await Record.ExceptionAsync(() => clock.PassUntilAsync(reader.ReadAsync("檢方今日起訴張文華。", ["張文華"], TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken), seconds: 60));
        return (calls, (int)(clock.GetUtcNow() - T0).TotalSeconds, failure);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, null, 3)]
    [InlineData(HttpStatusCode.ServiceUnavailable, null, 3)]
    [InlineData(HttpStatusCode.TooManyRequests, 20, 40)]
    public async Task A_refused_call_is_asked_again_after_a_growing_pause_or_the_one_the_server_names(HttpStatusCode status, int? retryAfter, int seconds) =>
        Assert.Equal((3, seconds, null), await RefusedAsync(2, status, retryAfter));

    [Fact]
    public async Task A_call_refused_until_its_time_is_nearly_out_ends_as_the_refusal_not_as_a_timeout()
    {
        var (calls, seconds, failure) = await RefusedAsync(int.MaxValue, HttpStatusCode.TooManyRequests);

        Assert.Equal((6, 31, HttpStatusCode.TooManyRequests), (calls, seconds, Assert.IsType<HttpRequestException>(failure).StatusCode));
    }

    [Fact]
    public async Task A_call_past_the_ones_allowed_at_once_waits_for_its_turn()
    {
        var (held, calls) = (new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously), 0);
        using var http = new HttpClient(new PlatformStub((_, _) => ++calls == 1 ? held.Task : Task.FromResult(Reply("""{"persons":[]}""")))) { BaseAddress = new Uri("http://llm.test/v1") };
        var reader = new LlmStageReader(new LlmChat(http, "gemma4") { Turns = new(1) }, StageLimits.None);
        Task<StageAnswer?> Ask() => reader.ReadAsync("檢方今日起訴張文華。", ["張文華"], TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        var (first, second) = (Ask(), Ask());
        Assert.Equal((1, false), (calls, second.IsCompleted));
        held.SetResult(Reply("""{"persons":[]}"""));

        Assert.Equal([new StageAnswer(LegalStage.Unknown), new StageAnswer(LegalStage.Unknown)], await Task.WhenAll(first, second));
    }
}
