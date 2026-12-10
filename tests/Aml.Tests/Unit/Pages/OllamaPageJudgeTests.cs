using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Models;

namespace Aml.Tests.Unit.Pages;

/// <summary>The page judgment's language model against a stand-in Ollama server (no network): what it sends, how it reads the
/// reply, and the kind of each failure it reports.</summary>
public class OllamaPageJudgeTests
{
    private sealed class Server(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply) : HttpMessageHandler
    {
        public JsonNode? Body { get; private set; }
        public Uri? Uri { get; private set; }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            (Uri, Body) = (request.RequestUri, JsonNode.Parse(request.Content!.ReadAsStream(cancellationToken)));
            return reply(request, cancellationToken);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }

    private static HttpResponseMessage Reply(string content, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(new { model = "gemma4", message = new { role = "assistant", content }, done = true })) };

    private static HttpResponseMessage Held(CancellationToken ct)
    {
        // Never answers: only the call's cancellation ends it, so no reply can come before a late timer. The minute only
        // ends a hang (a limit that never fires) with its own failure.
        if (!ct.WaitHandle.WaitOne(TimeSpan.FromMinutes(1))) Assert.Fail("The request was not cancelled within a minute");
        throw new OperationCanceledException(ct);
    }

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

    [Fact]
    public async Task A_good_reply_gives_the_category_organised_and_parties_as_written()
    {
        var (answer, _, failures) = await Judge((_, _) => Reply("""{"category":"SCAM_CLAIM","organised":true,"parties":[{"name":"宏達投資公司","kind":"FIRM"},{"name":"張文華","kind":"PERSON"},{"name":"穩賺專案","kind":"PRODUCT"}]}"""));

        Assert.Equal((PageCategory.ScamClaim, true), (answer!.Category, answer.Organised));
        Assert.Equal([new PageParty("宏達投資公司", PagePartyKind.Firm), new PageParty("張文華", PagePartyKind.Person), new PageParty("穩賺專案", PagePartyKind.Product)], answer.Parties);
        Assert.Empty(failures);
    }

    // No default label: a reply that cannot be read, or holds a value outside the schema, is no answer.
    [Theory]
    [InlineData("not json")]
    [InlineData("""{"category":"FRAUD","organised":false,"parties":[]}""")]
    [InlineData("""{"category":"CRIME","organised":false,"parties":[{"name":"張文華","kind":"COMPANY"}]}""")]
    [InlineData("""{"category":"CRIME","organised":false,"parties":[{"name":"張文華"}]}""")]
    [InlineData("""{"category":"CRIME","organised":"no","parties":[]}""")]
    [InlineData("""{"category":"CRIME","organised":false}""")]
    [InlineData("""{"organised":false,"parties":[]}""")]
    [InlineData("""[]""")]
    public async Task An_unreadable_reply_is_no_answer_reported_as_invalid_data(string content)
    {
        var (answer, _, failures) = await Judge((_, _) => Reply(content));

        Assert.Null(answer);
        Assert.Equal(["InvalidDataException"], failures);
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

    [Fact]
    public async Task It_sends_the_measured_prompt_with_the_page_text_the_schema_and_the_options()
    {
        var (_, server, _) = await Judge((_, _) => Reply("""{"category":"NONE","organised":false,"parties":[]}"""));
        var body = server.Body!;

        Assert.Equal("http://ollama.test:11434/api/chat", server.Uri!.ToString());
        Assert.Equal(("gemma4:12b-it-q4_K_M", false, false), ((string?)body["model"], (bool)body["stream"]!, (bool)body["think"]!));
        Assert.Equal("""{"temperature":0,"seed":1,"num_ctx":16384,"num_predict":1024}""", body["options"]!.ToJsonString());
        Assert.Equal("""{"type":"object","required":["category","organised","parties"],"properties":{"category":{"type":"string","enum":["CRIME","REGULATORY","CIVIL","OTHER_CRIME","SCAM_CLAIM","PRODUCT_COMPLAINT","NONE"]},"organised":{"type":"boolean"},"parties":{"type":"array","maxItems":30,"items":{"type":"object","required":["name","kind"],"properties":{"name":{"type":"string"},"kind":{"type":"string","enum":["PERSON","FIRM","PRODUCT"]}}}}}}""",
            body["format"]!.ToJsonString());
        var prompt = (string)body["messages"]![0]!["content"]!;
        Assert.StartsWith("你是金融機構的負面資訊篩選員。只根據下面這一頁的文字，判斷它屬於哪一類。\n", prompt, StringComparison.Ordinal);
        Assert.EndsWith("頁面文字：\n<<<\n宏達投資公司涉嫌違法吸金，負責人張文華遭起訴。\n>>>", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_version_is_the_model_and_the_first_12_hex_digits_of_the_measured_prompt_s_sha256()
    {
        using var http = new HttpClient();

        // The SHA-256 of page-judgment-prompt.txt as committed (LF), the measured prompt with {{TEXT}} for its placeholder.
        Assert.Equal("gemma4:12b-it-q4_K_M:b64492afbfab", new OllamaPageJudge(http, "gemma4:12b-it-q4_K_M").Version);
        Assert.Equal(2, OllamaPageJudge.Prompt.Split("{{TEXT}}").Length);
    }
}
