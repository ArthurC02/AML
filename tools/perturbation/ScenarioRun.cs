using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aml.Infra.Search.Gemini;
using Aml.Services.Cases;
using Aml.Core.Search;
using Aml.Core.PublicTextReading.Lookups;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed partial class ScenarioRun
{
    private static readonly string Dir = Environment.GetEnvironmentVariable("AML_SCENARIOS")
        ?? throw new InvalidOperationException("Missing scenario directory");
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_scenario_runs_from_its_files_to_its_workbook()
    {
        var cases = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(Dir, "scenarios.json"), Ct))!.AsArray().Select(n => n!).ToArray();
        Directory.CreateDirectory(Path.Combine(Dir, "out"));
        // Fixed lanes keep cache history reproducible. A simulated outage must start cold.
        await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(async () =>
        {
            var port = 20000 + Environment.ProcessId % 4000 * 6 + i;
            var lane = cases.Where((_, index) => index % 6 == i);
            foreach (var batch in lane.GroupBy(c => c["llm"] is null && c["platform"] is null ? "" : c["id"]!.GetValue<string>()))
                await new Lane(port).RunAsync(batch);
        }, Ct)));
    }

    private sealed class Lane(int port)
    {
        private JsonNode now = new JsonObject();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private ConcurrentQueue<JsonObject> calls = new();
        private int webCalls, searches;

        public async Task RunAsync(IEnumerable<JsonNode> cases)
        {
            using var listener = new HttpListener();
            var llm = $"http://127.0.0.1:{port}/";
            listener.Prefixes.Add(llm);
            listener.Start();
            _ = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    try { var call = await listener.GetContextAsync(); _ = Task.Run(() => AnswerAsync(call)); }
                    catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
                }
            }, Ct);
            await using var platform = new PlatformHost(s =>
            {
                s.AddSingleton<IWebSearch>(new GeminiWebSearch(new HttpClient(new WebStub(Google)),
                    GeminiSettings.Read("gemini", "stand-in-key", "stand-in", "https://gemini.example.test/")!, WebStub.Dns(), TimeProvider.System));
                s.AddSite(WebStub.Site(Web));
            }, "Warning", "Development", [("Search:AllowedHosts:0", "news.example.test"), ("StageModels:LlmUrl", llm), ("StageModels:LlmModel", "stand-in"),
                ("Batch:RetryDelay", "00:00:01")]);
            using var through = new HttpMessageInvoker(platform.Server.CreateHandler());
            await using var bank = new ApiHost();
            await using var split = bank.OnPlatform(new PlatformStub((r, stop) => PlatformAsync(through, r, stop)), ("Batch:RetryDelay", "00:00:01"), ("CaseWorkflow:MaxWaitHours", "0.002"), ("CaseDocuments:MaxWaitMinutes", "60"))
                .With(s => s.AddSingleton(new Aml.Core.Cases.State.CaseWorkflow(true, true)));
            using var client = split.CreateClient();
            foreach (var scenario in cases) await CaseAsync(client, scenario);
            listener.Stop();
        }

        private async Task CaseAsync(HttpClient client, JsonNode scenario)
        {
            (now, calls, webCalls, searches) = (scenario, new(), 0, 0);
            var id = scenario["id"]!.GetValue<string>();
            var metrics = new JsonObject { ["id"] = id };
            await StepsAsync(client, scenario, metrics);
            metrics["llm"] = new JsonArray([.. calls.Select(c => (JsonNode)c)]);
            metrics["web"] = webCalls;
            metrics["searches"] = searches;
            await SaveAsync(id + ".metrics", metrics);
        }

        private async Task StepsAsync(HttpClient client, JsonNode scenario, JsonObject metrics)
        {
            var id = scenario["id"]!.GetValue<string>();
            var files = scenario["files"]!.AsObject().ToDictionary(f => f.Key, f => f.Value!.GetValue<string>());
            var urls = (scenario["pageUrls"]?.AsArray() ?? []).Select(u => ("pageUrls", u!.GetValue<string>())).ToArray();
            clock.Restart();
            var created = await client.PostAsync("/api/v1/cases", ApiCalls.CaseForm(id, id + "-event", files, urls), Ct).JsonAsync(HttpStatusCode.Accepted);
            metrics["createMs"] = clock.ElapsedMilliseconds;
            var at = $"/api/v1/cases/{created.At("caseId")}";
            metrics["settledMs"] = await SettledAsync(client, at);
            var summary = await client.GetNodeAsync($"{at}?view=summary");
            metrics["step"] = summary.At("progress/step");
            metrics["lookupStatus"] = summary["judgmentLookup"]?.At("status");
            metrics["searchStatus"] = summary["webSearch"]?.At("status");
            var detail = await client.GetNodeAsync(at);
            await SaveAsync(id + ".final", await client.GetNodeAsync($"{at}/revisions/{detail.At("case/currentRevision")}"));
            var before = clock.ElapsedMilliseconds;
            using var report = await client.GetAsync($"{at}/report", Ct);
            metrics["report"] = (int)report.StatusCode;
            await File.WriteAllBytesAsync(Path.Combine(Dir, "out", id + ".xlsx"), await report.Content.ReadAsByteArrayAsync(Ct), Ct);
            metrics["reportMs"] = clock.ElapsedMilliseconds - before;
        }

        private async Task<long> SettledAsync(HttpClient client, string at)
        {
            var (last, seen, from) = ("", clock.ElapsedMilliseconds, clock.ElapsedMilliseconds);
            for (var still = 0; still < 6;)
            {
                await Task.Delay(50, Ct);
                var node = await client.GetNodeAsync($"{at}?view=summary");
                var revision = node.At("currentRevision")!;
                var pending = node.At("progress/state") == "RUNNING";
                if (revision != last) (last, still, seen) = (revision, 0, clock.ElapsedMilliseconds);
                else still = pending ? 0 : still + 1;
                if (clock.ElapsedMilliseconds - from > 60_000) return -1;
            }
            return seen;
        }

        private static Task SaveAsync(string name, JsonNode node) => File.WriteAllTextAsync(Path.Combine(Dir, "out", name + ".json"), node.ToJsonString(Readable), Ct);

        private (HttpStatusCode, string, byte[])? Web(Uri url)
        {
            Interlocked.Increment(ref webCalls);
            if (now["pages"]?[url.AbsoluteUri] is not { } page) return null;
            if (page["delayMs"] is { } delay) Thread.Sleep(delay.GetValue<int>());
            return ((HttpStatusCode)(page["status"]?.GetValue<int>() ?? 200), page["type"]?.GetValue<string>() ?? "text/html", Encoding.UTF8.GetBytes(page["body"]?.GetValue<string>() ?? ""));
        }

        private (HttpStatusCode, string, byte[]) Google(Uri url)
        {
            var found = (now["search"]?.AsArray() ?? []).Select(u => u!.GetValue<string>()).ToList();
            if (url.Host != "gemini.example.test") return (HttpStatusCode.Found, "location:" + found[int.Parse(url.Segments[^1], System.Globalization.CultureInfo.InvariantCulture)], []);
            Interlocked.Increment(ref searches);
            var chunks = found.Select((_, i) => new { web = new { uri = $"https://vertexaisearch.cloud.google.com/grounding-api-redirect/{i}", title = "news.example.test" } });
            return (HttpStatusCode.OK, "application/json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                candidates = new[] { new { finishReason = "STOP", groundingMetadata = new { searchEntryPoint = new { renderedContent = "<div></div>" }, groundingChunks = chunks } } },
            }));
        }

        private async Task<HttpResponseMessage> PlatformAsync(HttpMessageInvoker through, HttpRequestMessage request, CancellationToken stop)
        {
            if (now["platform"]?.GetValue<string>() == "down") return new(HttpStatusCode.ServiceUnavailable);
            var texts = (now["judgment"]?["texts"]?.AsArray() ?? []).Select(t => DocumentLookups.Judgment(t!.GetValue<string>())).ToList();
            if (request.RequestUri!.AbsolutePath == "/v1/lookups")
            {
                if (now["judgment"]?["fails"] is not null) return new(HttpStatusCode.ServiceUnavailable);
                var asked = JsonNode.Parse(await request.Content!.ReadAsStringAsync(stop))!["nameForms"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
                var found = texts.Select(t => (Text: t, Person: t.Persons!.FirstOrDefault(p => asked.Contains(p.Name)))).Where(x => x.Person is not null).ToList();
                return Reply("application/json", JsonSerializer.Serialize(new LookupPersonsResponse(true, [], FakeJudgmentLookup.Covered,
                    [.. found.Select(x => new LookedUpPerson(x.Text with { Text = null, Persons = null, OtherEvents = null }, x.Person!))], 0), AmlJson.Options));
            }
            if (request.RequestUri.AbsolutePath == "/v1/documents/lookup" && texts.Count > 0)
            {
                var body = await request.Content!.ReadAsStringAsync(stop);
                var held = texts.FirstOrDefault(t => body.Contains(t.DocumentId.ToString(), StringComparison.Ordinal));
                if (held is not null && HexId().Count(body) == 1)
                    return Reply(GetDocumentsRequest.MediaType, $$"""{"documentId":"{{held.DocumentId}}","document":{{JsonSerializer.Serialize(held, AmlJson.Options)}}}""" + "\n"
                        + """{"end":true,"complete":true,"pending":[]}""" + "\n");
            }
            return await through.SendAsync(request, stop);
        }

        private static HttpResponseMessage Reply(string type, string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };

        private async Task AnswerAsync(HttpListenerContext call)
        {
            using var reader = new StreamReader(call.Request.InputStream, Encoding.UTF8);
            var prompt = JsonNode.Parse(await reader.ReadToEndAsync(Ct))!["messages"]!.AsArray()[^1]!["content"]!.GetValue<string>();
            var kind = prompt switch
            {
                _ when prompt.Contains("負面資訊篩選員", StringComparison.Ordinal) => "judge",
                _ when prompt.Contains("人員清單", StringComparison.Ordinal) => "stage",
                _ when prompt.Contains("找出下列三種事實", StringComparison.Ordinal) => "facts",
                _ => "second",
            };
            if (now["llm"]?.GetValue<string>() == "down")
            {
                call.Response.StatusCode = 500;
                call.Response.Close();
                return;
            }
            var article = (now["articles"]?.AsArray() ?? []).FirstOrDefault(a => prompt.Contains(a!["marker"]!.GetValue<string>(), StringComparison.Ordinal));
            var person = PersonLine().Match(prompt);
            JsonNode answer = kind switch
            {
                "judge" => new JsonObject { ["category"] = article?["category"]?.DeepClone() ?? "NONE", ["organised"] = false, ["parties"] = article?["parties"]?.DeepClone() ?? new JsonArray() },
                "facts" => article?["facts"]?.DeepClone() ?? JsonNode.Parse("""{"method":[],"place":[],"date":[]}""")!,
                "stage" => StageOf(article, person.Groups[1].Value, person.Groups[2].Value),
                _ => JsonNode.Parse("""{"answer":"not_stated","quote":"","subject":"no","status":"not_happened"}""")!,
            };
            var text = answer.ToJsonString(Readable);
            calls.Enqueue(new JsonObject { ["kind"] = kind, ["known"] = article is not null });
            var body = JsonSerializer.SerializeToUtf8Bytes(new { model = "stand-in", choices = new[] { new { message = new { role = "assistant", content = text } } }, usage = new { prompt_tokens = 20_000 } });
            call.Response.ContentType = "application/json";
            await call.Response.OutputStream.WriteAsync(body, Ct);
            call.Response.Close();
        }

        private static JsonObject StageOf(JsonNode? article, string id, string called)
        {
            var said = article?["persons"]?.AsObject().FirstOrDefault(p => called.Contains(p.Key, StringComparison.Ordinal)).Value;
            return new JsonObject { ["persons"] = new JsonArray(new JsonObject { ["id"] = id, ["stage"] = said?["stage"]?.DeepClone() ?? "UNKNOWN", ["quote"] = said?["quote"]?.DeepClone() ?? "" }) };
        }
    }

    [GeneratedRegex("<<<人員清單開始>>>\\s*([^：\\s]+)：([^\n]*)")]
    private static partial Regex PersonLine();

    [GeneratedRegex("[0-9a-f]{64}")]
    private static partial Regex HexId();
}
