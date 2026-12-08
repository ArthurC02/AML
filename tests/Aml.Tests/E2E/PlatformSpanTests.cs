using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Aml.Tests.E2E;

/// <summary>Run alone: the ASP.NET Core instrumentation of every host in the process enriches every request span, so another
/// test's bank host (which records the path) would write into the platform's spans.</summary>
[CollectionDefinition(nameof(PlatformSpanTests), DisableParallelization = true)]
public sealed class PlatformSpanRunAlone;

/// <summary>A caller's URL, in an unmatched path or a query, comes back in no answer of the platform and in no request span.</summary>
[Collection(nameof(PlatformSpanTests))]
public sealed class PlatformSpanTests
{
    internal const string Marker = "QZMARK7";

    /// <summary>An unmatched path and a query, each holding <see cref="Marker"/>: 404 and 400 query refused, neither body quoting it.</summary>
    internal static async Task AssertNoMarkerAnsweredAsync(HttpClient client, CancellationToken ct)
    {
        using var unmatched = await client.GetAsync($"/v1/{Marker}-chang", ct);
        using var queried = await client.PostAsync($"/v1/readings?name={Marker}",
            new StringContent("""{"items":[{"texts":["檢方起訴。"],"names":["張文華"]}]}""", Encoding.UTF8, "application/json"), ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.BadRequest), (unmatched.StatusCode, queried.StatusCode));
        var refusal = JsonNode.Parse(await queried.Content.ReadAsStringAsync(ct))!;
        Assert.Equal(("The request has a query string; no operation takes one.", "NOT_ALLOWED"), ((string?)refusal["detail"], (string?)refusal["errors"]![0]!["problem"]));
        Assert.DoesNotContain(Marker, await unmatched.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, refusal.ToJsonString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Records the request spans of this test's requests only. The listener hears every host in the process, so each test sends
    /// its own trace id (traceparent) and keeps only the spans of that trace: another test's host, also one that records the
    /// path, cannot add a span or satisfy the count waited for.
    /// </summary>
    private sealed class OwnSpans : IDisposable
    {
        private readonly ActivityTraceId _trace = ActivityTraceId.CreateRandom();
        private readonly ActivityListener _listener;
        public ConcurrentQueue<string> Spans { get; } = new();

        public OwnSpans()
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = s => s.Name == "Microsoft.AspNetCore",
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
                ActivityStopped = a =>
                {
                    if (a.TraceId == _trace) Spans.Enqueue($"{a.DisplayName} {string.Join(" ", a.TagObjects.Select(t => $"{t.Key}={t.Value}"))}");
                },
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public void Send(HttpClient client) => client.DefaultRequestHeaders.Add("traceparent", $"00-{_trace}-{ActivitySpanId.CreateRandom()}-01");

        // A span stops when its request ends, which the client may see first: the spans are waited for, then read.
        public Task<int> WaitAsync(int count, CancellationToken ct) => Wait.UntilAsync(() => Task.FromResult(Spans.Count), n => n >= count, $"{count} request spans", ct);

        public void Dispose() => _listener.Dispose();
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
        Assert.Contains(own.Spans, s => s.StartsWith("GET", StringComparison.Ordinal)); // the spans were seen
        Assert.False(own.Spans.Any(s => s.Contains(Marker, StringComparison.Ordinal)), string.Join("\n", own.Spans));
    }

    // The bank host's query holds a searched name or a subjectRef: no request span records it (url.query), not even redacted.
    [Fact]
    public async Task The_bank_host_s_request_spans_carry_no_query()
    {
        var ct = TestContext.Current.CancellationToken;
        using var own = new OwnSpans();
        await using var host = new ApiHost();
        using var client = host.CreateClient();
        own.Send(client);

        using var search = await client.GetAsync($"/api/profiles/search?name={Marker}", ct);
        using var cases = await client.GetAsync($"/api/cases?subjectRef={Marker}", ct);

        Assert.Equal(HttpStatusCode.OK, cases.StatusCode);
        await own.WaitAsync(2, ct);
        var spans = own.Spans;
        Assert.Equal(2, spans.Count);
        Assert.Contains(spans, s => s.Contains("/api/cases", StringComparison.Ordinal)); // the spans were seen, with their path
        Assert.False(spans.Any(s => s.Contains(Marker, StringComparison.Ordinal) || s.Contains("url.query", StringComparison.Ordinal)), string.Join("\n", spans));
    }
}
