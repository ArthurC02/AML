using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.JudicialYuan;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>The source's hours and its tokens (external-sources.md#court-judgments-source-1).</summary>
[Architecture(typeof(JudgmentApi))]
public sealed class JudgmentApiHoursTests : IDisposable
{
    private readonly JudgmentServer _server = new();

    public JudgmentApiHoursTests() => _server.Texts[JudgmentWorld.First] = JudgmentWorld.Text;

    public void Dispose() => _server.Dispose();

    private static Task<PageFetch> FetchAsync(JudgmentApi api) => api.FetchAsync(JudgmentId.Parse(JudgmentWorld.First), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("2026-12-16T00:04:59+08:00", false)]
    [InlineData("2026-12-16T00:05:00+08:00", true)]
    [InlineData("2026-12-16T05:54:59+08:00", true)]
    [InlineData("2026-12-16T05:55:00+08:00", false)]
    [InlineData("2026-12-16T12:00:00+08:00", false)]
    public async Task Outside_its_hours_the_source_is_not_asked(string at, bool open)
    {
        var api = _server.Api(new ManualTimeProvider(DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture)));
        var fetched = await FetchAsync(api);
        Assert.Equal(open ? (null, false) : ("JUDGMENT_SOURCE_CLOSED", true), (fetched.Problem, fetched.Transient));
        Assert.Equal(open ? 2 : 0, _server.Asked.Count);
        Assert.Equal(open ? null : "JUDGMENT_SOURCE_CLOSED", (await api.ChangedAsync(TestContext.Current.CancellationToken)).Problem);
    }

    [Fact]
    public async Task A_token_serves_until_it_is_old_or_refused()
    {
        var clock = new ManualTimeProvider(JudgmentWorld.T0.AddMinutes(-50));
        var api = _server.Api(clock);
        await FetchAsync(api);
        await FetchAsync(api);
        Assert.Equal(["Auth", "JDoc", "JDoc"], _server.Asked.Select(a => a.Operation));

        // Another service took a token since, if the source keeps only the last one.
        _server.Tokens++;
        _server.Asked.Clear();
        Assert.Null((await FetchAsync(api)).Problem);
        Assert.Equal(["JDoc", "Auth", "JDoc"], _server.Asked.Select(a => a.Operation));

        clock.Advance(TimeSpan.FromHours(24));
        _server.Asked.Clear();
        Assert.Null((await FetchAsync(api)).Problem);
        Assert.Equal(["Auth", "JDoc"], _server.Asked.Select(a => a.Operation));
    }

    // Twenty tasks at once and one later: the password is tried once an hour.
    [Fact]
    public async Task A_refused_account_is_tried_once_an_hour_by_however_many_tasks()
    {
        var clock = new ManualTimeProvider(JudgmentWorld.T0);
        using var api = _server.Api(clock, "wrong");

        Assert.All(await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => FetchAsync(api))), f => Assert.Equal(("JUDGMENT_ACCOUNT_REFUSED", true), (f.Problem, f.Transient)));
        clock.Advance(JudgmentApi.RefusedFor - TimeSpan.FromTicks(1));
        Assert.Equal("JUDGMENT_ACCOUNT_REFUSED", (await api.ChangedAsync(TestContext.Current.CancellationToken)).Problem);
        Assert.Equal(["Auth"], _server.Asked.Select(a => a.Operation));

        clock.Advance(TimeSpan.FromTicks(1));
        await FetchAsync(api);
        Assert.Equal(["Auth", "Auth"], _server.Asked.Select(a => a.Operation));
    }

    [Fact]
    public async Task An_account_whose_new_tokens_are_refused_is_left_for_an_hour_too()
    {
        var clock = new ManualTimeProvider(JudgmentWorld.T0);
        using var api = _server.Api(clock);
        _server.Instead = operation => operation == "JDoc" ? new(System.Net.HttpStatusCode.OK) { Content = new StringContent(JudgmentServer.Refused) } : null;

        Assert.Equal("JUDGMENT_ACCOUNT_REFUSED", (await FetchAsync(api)).Problem);
        Assert.Equal("JUDGMENT_ACCOUNT_REFUSED", (await FetchAsync(api)).Problem);
        Assert.Equal(["Auth", "JDoc", "Auth", "JDoc"], _server.Asked.Select(a => a.Operation));

        _server.Instead = _ => null;
        clock.Advance(JudgmentApi.RefusedFor);
        Assert.Null((await FetchAsync(api)).Problem);
    }

    [Fact]
    public async Task An_answer_past_the_largest_is_refused_and_not_tried_again()
    {
        _server.Texts[JudgmentWorld.First] = new string('a', 20 * 1024 * 1024);
        var fetched = await FetchAsync(_server.Api(new ManualTimeProvider(JudgmentWorld.T0)));
        Assert.Equal(("TOO_LARGE", false), (fetched.Problem, fetched.Transient));
    }
}
