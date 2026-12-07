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

    [Fact]
    public async Task A_caller_s_url_is_in_no_request_span()
    {
        var ct = TestContext.Current.CancellationToken;
        var spans = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a => spans.Enqueue($"{a.DisplayName} {string.Join(" ", a.TagObjects.Select(t => $"{t.Key}={t.Value}"))}"),
        };
        ActivitySource.AddActivityListener(listener);
        await using var host = new PlatformHost();
        using var client = host.CreateClient();

        await AssertNoMarkerAnsweredAsync(client, ct);

        Assert.Contains(spans, s => s.StartsWith("GET", StringComparison.Ordinal)); // the spans were seen
        Assert.False(spans.Any(s => s.Contains(Marker, StringComparison.Ordinal)), string.Join("\n", spans));
    }

    // The bank host's query holds a searched name or a subjectRef: no request span records it (url.query), not even redacted.
    [Fact]
    public async Task The_bank_host_s_request_spans_carry_no_query()
    {
        var ct = TestContext.Current.CancellationToken;
        var spans = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a => spans.Enqueue($"{a.DisplayName} {string.Join(" ", a.TagObjects.Select(t => $"{t.Key}={t.Value}"))}"),
        };
        ActivitySource.AddActivityListener(listener);
        await using var host = new ApiHost();
        using var client = host.CreateClient();

        using var search = await client.GetAsync($"/api/profiles/search?name={Marker}", ct);
        using var cases = await client.GetAsync($"/api/cases?subjectRef={Marker}", ct);

        Assert.Equal(HttpStatusCode.OK, cases.StatusCode);
        // A span stops when its request ends, which the client may see first: both are waited for, then read.
        await Wait.UntilAsync(() => Task.FromResult(spans.Count), n => n >= 2, "both request spans", ct);
        Assert.Contains(spans, s => s.Contains("/api/cases", StringComparison.Ordinal)); // the spans were seen, with their path
        Assert.False(spans.Any(s => s.Contains(Marker, StringComparison.Ordinal) || s.Contains("url.query", StringComparison.Ordinal)), string.Join("\n", spans));
    }
}
