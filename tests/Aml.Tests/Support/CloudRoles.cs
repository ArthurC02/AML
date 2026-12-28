extern alias platform;

using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.Web.Fetch;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using platform::Aml.Platform.Roles;

namespace Aml.Tests;

public static class CloudRoles
{
    public const string SearchUrl = "https://search.example.test";

    private static readonly (string, string)[] Store =
        [("GoogleCloud:Project", "project-1"), ("GoogleCloud:Location", "asia-east1"), ("GoogleCloud:Bucket", "bucket-1")];

    public static readonly string[] Operations = ["readUrls", "getDocument", "getDocuments", "searchWeb", "readText", "lookupPersons"];

    private static readonly (string, string)[] Bank = Caller("bank", Operations, ("PageText", "true"));

    public static string AccountOf(string caller) => $"aml-{caller}@project-1.iam.gserviceaccount.com";

    public static string TokenOf(string caller) => $"Bearer {TestJwt.Naming(AccountOf(caller))}";

    public static (string Key, string Value)[] Caller(string name, string[] operations, params (string Key, string Value)[] rights) =>
        [($"Callers:{name}:Account", AccountOf(name)), .. operations.Select((o, i) => ($"Callers:{name}:Operations:{i}", o)), .. rights.Select(r => ($"Callers:{name}:{r.Key}", r.Value))];

    public static (string Key, string Value)[] Settings(string role) =>
    [
        ("Platform:Role", role), .. Store, .. role switch
        {
            "evidence-api" => [.. Bank, .. Reader, ("Platform:SearchUrl", SearchUrl), ("Platform:Audience", SearchUrl), ("Platform:TimeoutSeconds", "90")],
            "search" => [("GoogleCloud:Tasks:Queue", "pages"), ("GoogleCloud:Tasks:JudgmentQueue", "judgments"), ("GoogleCloud:Tasks:Url", "https://acquisition.example.test"),
                ("GoogleCloud:Tasks:ServiceAccount", CloudStandIn.Queue.ServiceAccount), ("GoogleCloud:Tasks:MaxAttempts", "3"),
                ("Search:Provider", "vertex"), ("Search:Vertex:Model", "gemini-test"), ("Search:Vertex:Location", "asia-east1"),
                ("Search:AllowedHosts:0", "news.example.test")],
            _ => new (string, string)[] { ("GoogleCloud:Tasks:MaxAttempts", "3") }.Concat(Reader),
        },
    ];

    private static readonly (string, string)[] Reader =
        [("GoogleCloud:Dataset", "facts"), ("StageModels:LlmUrl", "http://gemma.example.test:11434"), ("StageModels:LlmModel", "gemma-test")];

    public static PlatformHost Host(string role, CloudStandIn cloud, TimeProvider clock, HttpMessageHandler? search = null, WebStub? web = null, ILoggerProvider? log = null,
        Action<IServiceCollection>? services = null, params (string Key, string Value)[] settings) =>
        new(s =>
        {
            s.AddSingleton(clock).AddSingleton<IGoogleTokens>(cloud);
            s.RemoveAll<IStageReader>().RemoveAll<IPageAssessor>().RemoveAll<PageAssessing>();
            s.AddHttpClient(GoogleApi.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => cloud);
            if (search is not null) s.AddHttpClient(SearchClients.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => search);
            if (web is not null) s.AddSingleton(new PoliteFetcher("test-agent", TimeSpan.Zero, WebStub.Dns(), web, clock));
            if (log is not null) s.AddSingleton(log);
            services?.Invoke(s);
        }, log is null ? "Warning" : "Trace", "Development", [.. Settings(role), .. settings])
        { ClientHeaders = [("Authorization", TokenOf("bank")), ("X-Aml-Caller", "bank")] };

    public static WebStub Web(Func<(HttpStatusCode, string, byte[])> article) => WebStub.Site(_ => article());

    public static HttpRequestMessage Delivery(System.Text.Json.JsonElement task, int retries)
    {
        var http = task.GetProperty("httpRequest");
        return new HttpRequestMessage(HttpMethod.Post, new Uri(http.GetProperty("url").GetString()!).AbsolutePath)
        {
            Content = new ByteArrayContent(http.GetProperty("body").GetBytesFromBase64()) { Headers = { { "Content-Type", http.GetProperty("headers").GetProperty("Content-Type").GetString() } } },
            Headers = { { "X-CloudTasks-TaskRetryCount", retries.ToString(System.Globalization.CultureInfo.InvariantCulture) } },
        };
    }

    public static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");
}

public sealed class Arrivals(HttpMessageHandler host) : DelegatingHandler(host)
{
    public List<string> Seen { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>());
        Seen.Add($"{request.Method} {request.RequestUri} {string.Join("; ", headers.Where(h => h.Key != "Content-Length").Select(h => $"{h.Key}={string.Join(',', h.Value)}"))}");
        return base.SendAsync(request, cancellationToken);
    }
}
