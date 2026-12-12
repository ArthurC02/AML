using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.Models;
using static Aml.Tests.OllamaStandIn;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The page judgment's language model against a stand-in Ollama server (no network): each failure reported by its kind,
/// and a cancelled caller no timeout.
/// </summary>
[Architecture(typeof(OllamaPageJudge))]
public class OllamaPageJudgeFailureTests
{

    private static async Task<(PageJudgeAnswer? Answer, Server Server, List<string> Failures)> Judge(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply,
        TimeSpan? limit = null)
    {
        var server = new Server(reply);
        var failures = new List<string>();
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434"), Timeout = TimeSpan.FromSeconds(120) };
        var answer = await new OllamaPageJudge(http, "gemma4:12b-it-q4_K_M", failures.Add)
            .JudgeAsync("宏達投資公司涉嫌違法吸金，負責人張文華遭起訴。", limit ?? TimeSpan.FromSeconds(120), TestContext.Current.CancellationToken);
        return (answer, server, failures);
    }

    [Theory]
    [InlineData("server error", "HttpRequestException")]
    [InlineData("transport error", "HttpRequestException")]
    [InlineData("no message", "InvalidDataException")]
    [InlineData("held past the limit", "TimeoutException")]
    public async Task A_failed_call_is_no_answer_reported_by_its_kind(string failure, string kind)
    {
        var (answer, _, failures) = await Judge((_, ct) => failure switch
        {
            "server error" => Reply("", HttpStatusCode.InternalServerError),
            "transport error" => throw new HttpRequestException("refused"),
            "no message" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") },
            _ => Held(ct),
        }, limit: TimeSpan.FromMilliseconds(50));

        Assert.Null(answer);
        Assert.Equal([kind], failures);
    }

    [Fact]
    public async Task A_cancelled_caller_is_no_timeout_the_call_throws_and_nothing_is_reported()
    {
        var failures = new List<string>();
        using var http = new HttpClient(new Server((_, ct) => Held(ct))) { BaseAddress = new Uri("http://ollama.test:11434") };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new OllamaPageJudge(http, "gemma4", failures.Add).JudgeAsync("某頁", TimeSpan.FromSeconds(120), new CancellationToken(canceled: true)));
        Assert.Empty(failures);
    }

}
