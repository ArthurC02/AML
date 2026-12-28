using System.Net;
using Aml.Infra.PublicTextReading.Llm;
using static Aml.Tests.LlmStandIn;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(LlmPageAssessor))]
public class LlmPageAssessorFailureTests
{
    [Theory]
    [InlineData("server error", "HttpRequestException")]
    [InlineData("transport error", "HttpRequestException")]
    [InlineData("no message", "InvalidDataException")]
    [InlineData("held past the limit", "TimeoutException")]
    public async Task A_failed_call_is_no_answer_reported_by_its_kind(string failure, string kind)
    {
        var failures = new List<string>();
        var limit = kind == nameof(TimeoutException) ? TimeSpan.FromMilliseconds(50) : TimeSpan.FromSeconds(120);
        using var server = new Server((_, ct) => failure switch
        {
            "server error" => Reply("", HttpStatusCode.InternalServerError),
            "transport error" => throw new HttpRequestException("refused"),
            "no message" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") },
            _ => Held(ct),
        });
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434") };

        Assert.Null(await new LlmPageAssessor(new LlmChat(http, "gemma4"), failures.Add).AssessAsync("某頁", limit, TestContext.Current.CancellationToken));
        Assert.Equal([kind], failures);
    }

    [Fact]
    public async Task A_cancelled_caller_is_no_timeout_the_call_throws_and_nothing_is_reported()
    {
        var failures = new List<string>();
        using var http = new HttpClient(new Server((_, ct) => Held(ct))) { BaseAddress = new Uri("http://ollama.test:11434") };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new LlmPageAssessor(new LlmChat(http, "gemma4"), failures.Add).AssessAsync("某頁", TimeSpan.FromSeconds(120), new CancellationToken(canceled: true)));
        Assert.Empty(failures);
    }
}
