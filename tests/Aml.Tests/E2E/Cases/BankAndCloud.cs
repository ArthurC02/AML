using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.Search;
using Aml.Infra.Search.Gemini;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.E2E.Cases;

public sealed record Article(string Text, string Stage = "UNKNOWN", string? Accused = null);

public sealed class Outside
{
    public Dictionary<string, Article> Articles { get; } = new(StringComparer.Ordinal);

    public List<string> Judgments { get; } = [];

    public List<string> SearchHits { get; } = [];

    public bool PlatformDown { get; set; }

    public bool ModelDown { get; set; }
}

public sealed partial class BankAndCloud : IAsyncLifetime
{
    private readonly WebApplication _model = Model();
    private readonly ApiHost _api = new();
    private PlatformHost _platform = null!;
    private HttpMessageInvoker _toPlatform = null!;
    private WebApplicationFactory<Program> _bank = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Outside Outside { get; set; } = new();

    public HttpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        _model.MapPost("/chat/completions", ModelAsync);
        await _model.StartAsync(Ct);
        _platform = new(services => services.AddSingleton<IWebSearch>(Gemini()).AddSite(WebStub.Site(Page)), settings:
            [("Search:AllowedHosts:0", "news.example.test"), ("StageModels:LlmUrl", _model.Urls.First()), ("StageModels:LlmModel", "stand-in"), ("Batch:RetryDelay", "00:00:00.050")]);
        _toPlatform = new(_platform.Server.CreateHandler());
        _bank = _api.OnPlatform(new PlatformStub(PlatformAsync), ("Batch:RetryDelay", "00:00:00.050"));
        Client = _bank.CreateClient();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _bank.DisposeAsync();
        await _api.DisposeAsync();
        _toPlatform.Dispose();
        await _platform.DisposeAsync();
        await _model.DisposeAsync();
    }

    private static WebApplication Model()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        return app;
    }

    private GeminiWebSearch Gemini() =>
        new(new HttpClient(new WebStub(Google)), GeminiSettings.Read("gemini", "stand-in", "stand-in", "https://gemini.example.test/")!, WebStub.Dns(), TimeProvider.System);

    private (HttpStatusCode, string, byte[]) Google(Uri url)
    {
        if (url.Host != "gemini.example.test") return (HttpStatusCode.Found, "location:" + Outside.SearchHits[int.Parse(url.Segments[^1], null)], []);
        var chunks = Outside.SearchHits.Select((_, i) => new { web = new { uri = $"https://vertexaisearch.cloud.google.com/grounding-api-redirect/{i}", title = "news.example.test" } });
        return (HttpStatusCode.OK, "application/json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            candidates = new[] { new { finishReason = "STOP", groundingMetadata = new { searchEntryPoint = new { renderedContent = "<div></div>" }, groundingChunks = chunks } } },
        }));
    }

    private (HttpStatusCode, string, byte[])? Page(Uri url) => Outside.Articles.GetValueOrDefault(url.AbsoluteUri) is not { } article ? null
        : WebStub.Html($"<html><head><title>社會新聞</title><meta property='article:published_time' content='2026-03-12T08:00:00+08:00'></head><body><article><p>{article.Text}</p></article></body></html>");

    private async Task<IResult> ModelAsync(HttpRequest request)
    {
        if (Outside.ModelDown) return Results.StatusCode(500);
        var prompt = (await JsonNode.ParseAsync(request.Body))!["messages"]![0]!["content"]!.GetValue<string>();
        var article = Outside.Articles.Values.FirstOrDefault(a => prompt.Contains(a.Text, StringComparison.Ordinal)) ?? new("");
        return Results.Json(new { choices = new[] { new { message = new { role = "assistant", content = Answer(prompt, article) } } }, usage = new { prompt_tokens = 20_000 } });
    }

    private static string Answer(string prompt, Article article)
    {
        if (prompt.Contains("負面資訊篩選員", StringComparison.Ordinal))
            return JsonSerializer.Serialize(new { category = article.Accused is null ? "NONE" : "CRIME", organised = false, parties = article.Accused is { } name ? new[] { new { name, kind = "PERSON" } } : [] });
        if (AskedPerson().Match(prompt) is not { Success: true } person) return """{"method":[],"place":[],"date":[]}""";
        var accused = article.Accused is { } him && person.Value.Contains(him, StringComparison.Ordinal);
        return JsonSerializer.Serialize(new { persons = new[] { new { id = "1", stage = accused ? article.Stage : "UNKNOWN", quote = accused ? article.Text : "" } } });
    }

    private async Task<HttpResponseMessage> PlatformAsync(HttpRequestMessage request, CancellationToken stop)
    {
        if (Outside.PlatformDown) return new(HttpStatusCode.ServiceUnavailable);
        var judgments = Outside.Judgments.ConvertAll(DocumentLookups.Judgment);
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(stop);
        var held = judgments.Find(j => body.Contains(j.DocumentId.ToString(), StringComparison.Ordinal));
        return (request.RequestUri!.AbsolutePath, held) switch
        {
            ("/v1/lookups", _) => Found(judgments, body),
            ("/v1/documents/lookup", { } judgment) => Held(judgment),
            _ => await _toPlatform.SendAsync(request, stop),
        };
    }

    private static HttpResponseMessage Found(List<DocumentRecord> judgments, string body)
    {
        var asked = JsonNode.Parse(body)!["nameForms"]!.AsArray().Select(name => name!.GetValue<string>()).ToList();
        var persons = judgments.SelectMany(j => j.Persons!.Where(p => asked.Contains(p.Name)).Select(p => new LookedUpPerson(j with { Text = null, Persons = null, OtherEvents = null }, p)));
        return Reply("application/json", JsonSerializer.Serialize(new LookupPersonsResponse(true, [], FakeJudgmentLookup.Covered, [.. persons], 0), AmlJson.Options));
    }

    private static HttpResponseMessage Held(DocumentRecord judgment) => Reply(GetDocumentsRequest.MediaType,
        $$"""{"documentId":"{{judgment.DocumentId}}","document":{{JsonSerializer.Serialize(judgment, AmlJson.Options)}}}""" + "\n" + """{"end":true,"complete":true,"pending":[]}""" + "\n");

    private static HttpResponseMessage Reply(string type, string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };

    [GeneratedRegex("<<<人員清單開始>>>\\s*[^\n]+")]
    private static partial Regex AskedPerson();
}
