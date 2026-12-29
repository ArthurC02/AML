using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Aml.Hosting.Host;

namespace Aml.Tests.Integration.Host;

[CollectionDefinition(nameof(PlatformSpanTests), DisableParallelization = true)]
public sealed class PlatformSpanRunAlone;

[Collection(nameof(PlatformSpanTests))]
[Integration(typeof(HostSetup))]
public sealed class PlatformSpanTests
{
    internal const string Marker = "QZMARK7";

    internal static async Task AssertNoMarkerAnsweredAsync(HttpClient client, CancellationToken ct)
    {
        using var unmatched = await client.GetAsync($"/v1/{Marker}-chang", ct);
        using var queried = await client.PostAsync($"/v1/readings?name={Marker}",
            new StringContent("""{"items":[{"texts":[{"text":"檢方起訴。"}],"names":["張文華"]}]}""", Encoding.UTF8, "application/json"), ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.BadRequest), (unmatched.StatusCode, queried.StatusCode));
        var refusal = JsonNode.Parse(await queried.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("The request has a query string; no operation takes one.", "NOT_ALLOWED"), ((string?)refusal["detail"], (string?)refusal["errors"]![0]!["problem"]));
        Assert.DoesNotContain(Marker, await unmatched.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, refusal.ToJsonString(), StringComparison.Ordinal);
    }

    private sealed class OwnSpans : IDisposable
    {
        private readonly ActivityTraceId _trace = ActivityTraceId.CreateRandom();
        private readonly StoppedActivities _activities;

        public OwnSpans() => _activities = new StoppedActivities("Microsoft.AspNetCore", a => a.TraceId == _trace);

        public IReadOnlyList<string> Spans => [.. _activities.Seen.Select(a => $"{a.DisplayName} {string.Join(" ", a.TagObjects.Select(t => $"{t.Key}={t.Value}"))}")];

        public void Send(HttpClient client) => client.DefaultRequestHeaders.Add("traceparent", $"00-{_trace}-{ActivitySpanId.CreateRandom()}-01");

        public Task<int> WaitAsync(int count, CancellationToken ct) => Wait.UntilAsync(() => Task.FromResult(_activities.Count), n => n >= count, $"{count} request spans", ct);

        public void Dispose() => _activities.Dispose();
    }

    [Fact]
    public async Task A_caller_s_url_is_in_no_request_span()
    {
        var ct = TestContext.Current.CancellationToken;
        using var own = new OwnSpans();
        await using var host = new PlatformHost();
        using var client = host.CreateClient();
        own.Send(client);

        await AssertNoMarkerAnsweredAsync(client, ct);

        await own.WaitAsync(2, ct);
        Assert.Equal(2, own.Spans.Count);
        Assert.Contains(own.Spans, s => s.StartsWith("GET", StringComparison.Ordinal));
        Assert.False(own.Spans.Any(s => s.Contains(Marker, StringComparison.Ordinal)), string.Join("\n", own.Spans));
    }

    [Fact]
    public async Task The_platform_s_request_span_carries_a_well_formed_request_id_only()
    {
        var ct = TestContext.Current.CancellationToken;
        const string id = "0123456789abcdef0123456789abcdef";
        using var own = new OwnSpans();
        await using var host = new PlatformHost();
        using var client = host.CreateClient();
        own.Send(client);

        foreach (var sent in new[] { id, id.ToUpperInvariant() })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/v1/documents/{new string('a', 64)}") { Headers = { { "X-Request-Id", sent } } };
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request, ct)).StatusCode);
        }

        await own.WaitAsync(2, ct);
        Assert.Equal(1, own.Spans.Count(s => s.Contains($"aml.platform.request_id={id}", StringComparison.Ordinal)));
        Assert.Equal(1, own.Spans.Count(s => s.Contains("aml.platform.request_id", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_bank_host_s_request_spans_carry_no_query()
    {
        var ct = TestContext.Current.CancellationToken;
        using var own = new OwnSpans();
        await using var host = new ApiHost();
        using var client = host.CreateClient();
        own.Send(client);

        using var search = await client.PostAsJsonAsync("/api/v1/profiles/search", new { name = Marker }, ct);
        using var cases = await client.GetAsync($"/api/v1/cases?subjectRef={Marker}", ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.MethodNotAllowed), (search.StatusCode, cases.StatusCode));
        await own.WaitAsync(2, ct);
        var spans = own.Spans;
        Assert.Equal(2, spans.Count);
        Assert.Contains(spans, s => s.Contains("/api/v1/cases", StringComparison.Ordinal));
        Assert.False(spans.Any(s => s.Contains(Marker, StringComparison.Ordinal) || s.Contains("url.query", StringComparison.Ordinal)), string.Join("\n", spans));
    }
}
