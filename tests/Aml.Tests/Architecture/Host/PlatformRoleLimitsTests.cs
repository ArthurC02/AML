extern alias platform;

using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using platform::Aml.Platform.Roles;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(PlatformRole), typeof(SearchClients))]
public sealed class PlatformRoleLimitsTests : IDisposable
{
    private const string Url = "https://news.example.test/case/1", Query = "{\"query\":\"q\",\"count\":10}";

    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
    private readonly CloudStandIn _cloud;

    public PlatformRoleLimitsTests() => _cloud = new(_clock);

    public void Dispose() => _cloud.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_search_that_does_not_answer_within_the_timeout_is_the_platform_unavailable()
    {
        using var search = new PlatformStub(async (_, ct) =>
        {
            _clock.Advance(TimeSpan.FromSeconds(89));
            Assert.False(ct.IsCancellationRequested);
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("not reached");
        });
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search);
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/searches", CloudRoles.Json(Query), Ct);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "/api/v1/codes/PLATFORM_UNAVAILABLE"),
            (answer.StatusCode, (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!["type"]));
    }

    [Fact]
    public async Task A_body_over_the_host_s_limit_is_the_caller_s_413_and_goes_no_further()
    {
        using var search = PlatformStub.Replying(HttpStatusCode.OK, "{}");
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search, settings: [("Api:MaxRequestBytes", "1024"), ("urls", "http://127.0.0.1:0")]);
        evidence.UseKestrel();
        evidence.StartServer();
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/documents", CloudRoles.Json(new string('x', 4096)), Ct);

        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, 0), (answer.StatusCode, search.Sent.Count));
    }

    [Fact]
    public async Task The_longest_readUrls_request_is_taken_whole()
    {
        string[] urls = [.. Enumerable.Range(100, 500).Select(i => $"https://news.example.test/{i}/".PadRight(2048, 'a'))];
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search.Server.CreateHandler(), settings: ("urls", "http://127.0.0.1:0"));
        evidence.UseKestrel();
        evidence.StartServer();
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/documents", CloudRoles.Json(System.Text.Json.JsonSerializer.Serialize(new { urls })), Ct);

        var head = JsonNode.Parse((await answer.Content.ReadAsStringAsync(Ct)).Split('\n')[0])!;
        Assert.Equal((HttpStatusCode.OK, 500), (answer.StatusCode, head["documents"]!.AsArray().Count(p => (string?)p!["receipt"]!["status"] == "PENDING")));
    }

    private sealed class CutShort : MemoryStream
    {
        private bool _begun;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_begun) throw new HttpIOException(HttpRequestError.ResponseEnded);
            _begun = true;
            "{\"said\":"u8.CopyTo(buffer.Span);
            return ValueTask.FromResult(8);
        }
    }

    [Fact]
    public async Task An_answer_of_search_cut_short_is_the_platform_unavailable_and_nothing_of_it_is_answered()
    {
        using var search = new PlatformStub(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new CutShort()) { Headers = { ContentType = new("application/json") } } });
        var log = new EveryLog();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search, log: log);
        using var bank = evidence.CreateClient();

        using var answer = await bank.PostAsync("/v1/searches", CloudRoles.Json(Query), Ct);

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "/api/v1/codes/PLATFORM_UNAVAILABLE"),
            (answer.StatusCode, (string?)JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!["type"]));
        Assert.Single(log.Entries, e => e.StartsWith("Warning | Platform searchWeb: search gave no answer of its own (The platform could not be reached (ResponseEnded).)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_bank_that_hangs_up_ends_the_call_to_search_and_is_not_logged_as_search_unavailable()
    {
        var (asked, ended) = (new TaskCompletionSource(), new TaskCompletionSource());
        using var search = new PlatformStub(async (_, ct) =>
        {
            await using var gone = ct.Register(ended.SetResult);
            asked.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("not reached");
        });
        var log = new EveryLog();
        await using var evidence = CloudRoles.Host("evidence-api", _cloud, _clock, search, log: log);
        using var bank = evidence.CreateClient();
        using var hangUp = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var call = bank.PostAsync("/v1/searches", CloudRoles.Json(Query), hangUp.Token);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await hangUp.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await Wait.UntilAsync(() => Task.FromResult(log.Entries.Any(e => e.StartsWith("Information | Request searchWeb:", StringComparison.Ordinal))), over => over, "the request's end", Ct);
        Assert.DoesNotContain(log.Entries, e => e.Contains("gave no answer", StringComparison.Ordinal));
    }

    private sealed class Draining : IHostedService
    {
        public TaskCompletionSource Answered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Answered.Task.WaitAsync(cancellationToken);
    }

    [Fact]
    public async Task A_stopping_acquisition_leaves_the_document_to_the_next_attempt_and_answers_in_time()
    {
        await using var search = CloudRoles.Host("search", _cloud, _clock);
        using var client = search.CreateClient();
        using (await client.PostAsync("/internal/documents", CloudRoles.Json($$"""{"urls":["{{Url}}"]}"""), Ct)) { }
        IHostApplicationLifetime? host = null;
        var draining = new Draining();
        await using var acquisition = CloudRoles.Host("acquisition", _cloud, _clock, web: CloudRoles.Web(() =>
        {
            host!.StopApplication();
            return (HttpStatusCode.OK, "text/html", "<p>內文</p>"u8.ToArray());
        }), services: s => s.AddSingleton<IHostedService>(draining));
        host = acquisition.Services.GetRequiredService<IHostApplicationLifetime>();
        Assert.Equal(TimeSpan.FromSeconds(8), acquisition.Services.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout);
        using var queue = acquisition.CreateClient();

        using var answer = await queue.SendAsync(CloudRoles.Delivery(Assert.Single(_cloud.Tasks).Value, 2), Ct);
        draining.Answered.SetResult();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        var document = DocumentId.Of(Url);
        Assert.Equal(Core.PublicTextReading.Documents.DocumentStatus.Pending, (await _cloud.Store().GetAsync(document, Ct))!.Record.Status);
        Assert.Contains($"pending/{document}", _cloud.Names);
    }
}
