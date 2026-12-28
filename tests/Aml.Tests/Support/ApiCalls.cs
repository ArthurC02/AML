using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests;

internal static class ApiCalls
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static MultipartFormDataContent Form(IReadOnlyDictionary<string, string> files, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, text) in files) form.Add(new StringContent(text), "files", name);
        foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
        return form;
    }

    public static MultipartFormDataContent CaseForm(string subjectRef, string triggerEventId, IReadOnlyDictionary<string, string> files, params (string Name, string Value)[] fields) =>
        Form(files, [("subjectRef", subjectRef), ("triggerEventId", triggerEventId), .. fields]);

    public static async Task<JsonNode> JsonAsync(this Task<HttpResponseMessage> answer, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await answer;
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode} for {(int)expected}: {body}");
        return JsonNode.Parse(body)!;
    }

    public static async Task<string> AnalysedIdAsync(this HttpClient http, Task<HttpResponseMessage> create) => (await http.AnalysedAsync(create)).At("caseId")!;

    public static async Task<JsonNode> AnalysedAsync(this HttpClient http, Task<HttpResponseMessage> create)
    {
        var caseId = (await create.JsonAsync(HttpStatusCode.Accepted)).At("caseId");
        return await http.UntilAsync($"/api/v1/cases/{caseId}?view=summary", c => c.At("currentRevision") != "0" || c.At("progress/state") == "FINISHED");
    }

    public static Task<JsonNode> FinishedCaseAsync(this HttpClient http, string caseId) => http.UntilAsync($"/api/v1/cases/{caseId}?view=summary", c => c.At("progress/state") == "FINISHED");

    public static Task<JsonNode> GetNodeAsync(this HttpClient http, string url) => http.GetAsync(url, Ct).JsonAsync();

    public static Task<JsonNode> UntilAsync(this HttpClient http, string url, Func<JsonNode, bool> done) => Wait.UntilAsync(() => http.GetNodeAsync(url), done, url, Ct);

    public static Task<JsonNode> FinishedRunAsync(this HttpClient http, string url) => http.UntilAsync(url, r => r.At("status") is "COMPLETED" or "FAILED");

    private static (bool Present, JsonNode? Value) Step(JsonNode? node, string step) => node switch
    {
        JsonObject o => (o.TryGetPropertyValue(step, out var value), value),
        JsonArray a => int.Parse(step, CultureInfo.InvariantCulture) is var i && i < a.Count ? (true, a[i]) : (false, null),
        _ => throw new InvalidOperationException($"No '{step}' in {Written(node)}"),
    };

    private static JsonNode? Present(JsonNode? node, string step) =>
        Step(node, step) is (true, var value) ? value : throw new InvalidOperationException($"No '{step}' in {Written(node)}");

    public static JsonNode? NodeAt(this JsonNode? node, string path) => path.Split('/').Aggregate(node, Present);

    public static string? At(this JsonNode? node, string path)
    {
        var steps = path.Split('/');
        var (present, value) = Step(steps[..^1].Aggregate(node, Present), steps[^1]);
        return present ? Written(value) : null;
    }

    public static IReadOnlyList<string> Texts(this JsonNode? node, string path) => [.. Assert.IsType<JsonArray>(node.NodeAt(path)).Select(Written)];

    private static string Written(JsonNode? value) => value?.GetValueKind() switch
    {
        null => "null",
        JsonValueKind.String => value.GetValue<string>() is var text && ReadsAsAnotherKind(text) ? $"\"{text}\"" : text,
        _ => value.ToJsonString(),
    };

    private static bool ReadsAsAnotherKind(string text) =>
        text is "" or "null" or "true" or "false" or ['"' or '{' or '[', ..] || decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);

    public static WebApplicationFactory<Program> With(this WebApplicationFactory<Program> host, Action<IServiceCollection> services, params (string Key, string Value)[] settings) =>
        host.WithWebHostBuilder(b =>
        {
            foreach (var (key, value) in settings) b.UseSetting(key, value);
            b.ConfigureTestServices(services);
        });

    public static WebApplicationFactory<Program> OnPlatform(this WebApplicationFactory<Program> bank, HttpMessageHandler platform, params (string Key, string Value)[] settings) =>
        bank.With(s => s.AddHttpClient(PlatformNewsStageReadings.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => platform), [("Platform:Url", "http://platform.test"), .. settings]);
}

internal sealed class FailingPlatform(int failures = int.MaxValue, HttpMessageHandler? then = null) : DelegatingHandler(then ?? new HttpClientHandler())
{
    private int _calls;

    public int Calls => _calls;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Interlocked.Increment(ref _calls) <= failures ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) : base.SendAsync(request, cancellationToken);
}

internal static class ArticleSite
{
    public static string Indicted(string name) => $"〔本報記者／臺北報導〕被告{name}涉嫌詐欺，遭臺北地檢署提起公訴。";

    public static WebStub Of(params string[] paragraphs) => Of(null, paragraphs);

    public static WebStub Of(ManualResetEventSlim? slow, params string[] paragraphs) => WebStub.Site(u =>
    {
        if (u.AbsolutePath.StartsWith("/slow/", StringComparison.Ordinal)) slow?.Wait(TimeSpan.FromSeconds(30));
        return WebStub.Html($"<html><body><article>{string.Concat(paragraphs.Select(p => $"<p>{p}</p>"))}</article></body></html>");
    });

    public static IServiceCollection AddSite(this IServiceCollection services, WebStub site, TimeProvider? clock = null) =>
        services.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), site, clock ?? TimeProvider.System));
}
