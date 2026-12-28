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
}
