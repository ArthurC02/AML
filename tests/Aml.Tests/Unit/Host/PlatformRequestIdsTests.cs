using System.Diagnostics;
using System.Net;
using System.Text;
using Aml.Infra.Platform;

namespace Aml.Tests.Unit.Host;

/// <summary>The bank's request id on every platform call (platform-contract.md#request-id): 32 lowercase hex characters,
/// random, sent as X-Request-Id, given to the log callback and set on the current span before the request is sent; nothing
/// else of the request changes.</summary>
[Unit(typeof(PlatformRequestIds))]
public class PlatformRequestIdsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 13, 0, 0, 0, TimeSpan.Zero);

    private static bool Hex32(string id) => id.Length == 32 && id.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    [Fact]
    public void An_id_is_32_lowercase_hex_characters()
    {
        var id = PlatformRequestIds.NewId();

        Assert.True(Hex32(id), id);
    }

    [Fact]
    public void A_thousand_ids_are_all_different()
    {
        var ids = Enumerable.Range(0, 1000).Select(_ => PlatformRequestIds.NewId()).ToList();

        Assert.Equal(1000, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.True(Hex32(id), id));
    }

    /// <summary>What the transport hands on, read when it is entered: headers, body and the log entries made by then.</summary>
    private sealed class Recording(List<(string Operation, string Id)> logged) : HttpMessageHandler
    {
        public List<(string Name, string Value)> Headers { get; } = [];
        public string? Body { get; private set; }
        public int LoggedWhenEntered { get; private set; } = -1;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LoggedWhenEntered = logged.Count;
            Headers.AddRange(request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .SelectMany(h => h.Value.Select(v => (h.Key, v))));
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<(Recording Sent, List<(string Operation, string Id)> Logged)> CallAsync(string json)
    {
        var logged = new List<(string Operation, string Id)>();
        var sent = new Recording(logged);
        using var http = new HttpClient(new PlatformRequestIds((operation, id) => logged.Add((operation, id))) { InnerHandler = sent })
        {
            BaseAddress = new Uri("http://platform.test/"),
        };
        using var message = PlatformCall.Request(HttpMethod.Post, "v1/searches", json);
        var (_, answer) = await PlatformCall.SendAsync(http, message, TimeSpan.FromSeconds(30), new ManualTimeProvider(T0), null, TestContext.Current.CancellationToken);
        answer!.Dispose();
        return (sent, logged);
    }

    [Fact]
    public async Task A_call_carries_one_request_id_logged_before_it_is_sent_and_nothing_else_changes()
    {
        const string json = """{"query":"q","count":10}""";
        using var span = new Activity("analysis").SetIdFormat(ActivityIdFormat.W3C).Start();

        var (sent, logged) = await CallAsync(json);

        // Header names are case-insensitive; .NET writes this one as its known spelling X-Request-ID.
        var id = Assert.Single(sent.Headers, h => h.Name.Equals(PlatformRequestIds.Header, StringComparison.OrdinalIgnoreCase)).Value;
        Assert.True(Hex32(id), id);
        Assert.Equal([("searchWeb", id)], logged);
        Assert.Equal(1, sent.LoggedWhenEntered);
        Assert.Equal(id, span.GetTagItem(PlatformRequestIds.Tag));
        Assert.Equal([("accept", "application/json"), ("content-type", "application/json; charset=utf-8"), ("x-request-id", id)],
            sent.Headers.Select(h => (h.Name.ToLowerInvariant(), h.Value)).OrderBy(h => h.Item1, StringComparer.Ordinal));
        Assert.DoesNotContain(sent.Headers, h => h.Name.ToLowerInvariant() is "traceparent" or "tracestate" or "baggage" or "request-id" or "correlation-context");
        Assert.Equal(json, sent.Body);
    }

    [Fact]
    public async Task Two_calls_of_the_same_request_carry_different_ids()
    {
        var first = await CallAsync("""{"query":"q","count":10}""");
        var second = await CallAsync("""{"query":"q","count":10}""");

        Assert.NotEqual(first.Logged.Single().Id, second.Logged.Single().Id);
    }

    [Theory]
    [InlineData("POST", "/v1/readings", "readText")]
    [InlineData("POST", "/v1/documents", "readUrls")]
    [InlineData("POST", "/v1/documents/lookup", "getDocuments")]
    [InlineData("GET", "/v1/documents/0a1b", "getDocument")]
    [InlineData("DELETE", "/v1/documents/0a1b", "other")]
    [InlineData("POST", "/v1/searches", "searchWeb")]
    [InlineData("POST", "/root/v1/searches", "searchWeb")]
    [InlineData("POST", "/v1/lookups", "lookupPersons")]
    [InlineData("GET", "/v1/searches", "other")]
    [InlineData("GET", "/health", "other")]
    public void The_operation_is_named_by_method_and_path(string method, string path, string operation) =>
        Assert.Equal(operation, PlatformRequestIds.Operation(new HttpMethod(method), path));

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0123456789abcdef0123456789abcde", false)]
    [InlineData("0123456789abcdef0123456789abcdef0", false)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF", false)]
    [InlineData("0123456789abcdef0123456789abcde\n", false)]
    [InlineData("0123456789abcdef 123456789abcdef", false)]
    [InlineData("0123456789abcdefg123456789abcdef", false)]
    [InlineData("\uFF10123456789abcdef0123456789abcdef", false)]
    [InlineData("\u0660123456789abcdef0123456789abcdef", false)]
    public void Only_32_lowercase_hex_characters_are_well_formed(string? id, bool wellFormed) =>
        Assert.Equal(wellFormed, PlatformRequestIds.IsWellFormed(id));
}
