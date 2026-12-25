extern alias platform;

using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Judgments;
using Aml.Services.PublicTextReading.Pages;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using platform::Aml.Platform.PublicTextReading;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>A judgment from the schedule's call to the lookup's index and out of it again (external-sources.md#court-judgments-source-1).</summary>
[Integration(typeof(JudgmentCollector), typeof(CollectionEndpoints), typeof(PageWork), typeof(BigQueryFactStore))]
public sealed class CollectionEndpointTests : IDisposable
{
    private readonly JudgmentWorld _world = new();
    private readonly EveryLog _log = new();

    public CollectionEndpointTests()
    {
        _world.Server.Changed["2026-12-09"] = [JudgmentWorld.First];
        _world.Server.Texts[JudgmentWorld.First] = JudgmentWorld.Text;
    }

    public void Dispose()
    {
        _log.Dispose();
        _world.Dispose();
    }

    private async Task<string> CollectAsync(bool account)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().AddProvider(_log);
        builder.Services.AddSingleton(account ? _world.Collector() : new JudgmentCollector(_world.Store, _world.Progress, JudgmentScope.Default, _world.Clock));
        await using var app = builder.Build();
        app.MapCollection();
        await app.StartAsync(TestContext.Current.CancellationToken);
        using var client = app.GetTestClient();
        using var answer = await client.PostAsync("/internal/collection", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private string[] Lines() => [.. _log.Entries.Where(e => e.Contains("udgments", StringComparison.Ordinal) && !e.Contains("HTTP", StringComparison.Ordinal)).Select(e => e.Split(" | ")[1])];

    [Fact]
    public async Task The_schedule_s_call_submits_the_judgments_and_tells_counts_and_days_alone()
    {
        Assert.Equal("""{"days":[{"day":"2026-12-09","listed":1,"unreadable":0,"inScope":1,"submitted":1,"pending":1,"completed":true}],"""
            + "\"coverage\":" + """null,"waiting":1,"problem":null}""", await CollectAsync(account: true));
        Assert.Equal(PageStatus.Pending, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);
        Assert.Equal(new JobOutcome.Done(), await _world.RunAsync(JudgmentWorld.First));
        Assert.Equal("""{"days":[],"coverage":{"from":"2026-12-09","through":"2026-12-09","notRead":0,"kinds":["M"],"courts":[]},"waiting":0,"problem":null}""", await CollectAsync(account: true));
        Assert.Equal(["Judgments changed on 12/09/2026: 1 listed, 0 no id, 1 in scope, 1 submitted now, 1 of them pending, completed True",
            "Collection of judgments: 1 days, covered from (null) through (null), (null) of them not read, 1 waiting, problem none",
            "Collection of judgments: 0 days, covered from 12/09/2026 through 12/09/2026, 0 of them not read, 0 waiting, problem none"], Lines());
        Assert.DoesNotContain(_log.Entries, e => e.Contains("金訴", StringComparison.Ordinal) || e.Contains("password-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_an_account_the_call_says_so()
    {
        Assert.Equal("""{"days":[],"coverage":null,"waiting":0,"problem":"JUDGMENT_SOURCE_NOT_CONFIGURED"}""", await CollectAsync(account: false));
        Assert.Empty(_world.Server.Asked);
    }

    // Changed: read again, found by the new text. Withdrawn: its document and its facts gone, not found, and nothing left to do.
    // Published again: found again.
    [Fact]
    public async Task A_judgment_is_found_by_its_persons_until_it_is_withdrawn_and_again_once_published_again()
    {
        async Task ChangeAsync(string? text)
        {
            _world.Clock.Advance(TimeSpan.FromDays(1));
            _world.Server.Changed.Clear();
            _world.Server.Changed[DateOnly.FromDateTime(_world.Clock.GetUtcNow().UtcDateTime.AddHours(8)).AddDays(-7).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)] = [JudgmentWorld.First];
            if (text is null) _world.Server.Texts.Remove(JudgmentWorld.First);
            else _world.Server.Texts[JudgmentWorld.First] = text;
            await _world.CollectAsync();
            Assert.Equal(new JobOutcome.Done(), await _world.RunAsync(JudgmentWorld.First));
            Assert.False(_world.Marked(JudgmentWorld.First));
        }
        var id = JudgmentWorld.IdOf(JudgmentWorld.First);
        await _world.CollectAsync();
        Assert.Equal(new JobOutcome.Done(), await _world.RunAsync(JudgmentWorld.First));

        var read = (await _world.DocumentAsync(JudgmentWorld.First))!;
        Assert.Equal((PageStatus.Read, "詐欺等", "JY:" + JudgmentWorld.First + "-1"), (read.Status, read.Title, read.Persons![0].ProfileKey.ToString()));
        Assert.Equal([id], await _world.FindAsync("張文華"));
        Assert.Equal("JY:" + JudgmentWorld.First, _world.Cloud.Facts[^1]["document_key"]);

        // The day of the change is a week past: what was fetched since then holds it, and is not fetched again.
        await _world.CollectAsync();
        var fetches = _world.Server.Asked.Count(a => a.Operation == "JDoc");
        _world.Clock.Advance(TimeSpan.FromDays(7));
        await ChangeAsync("主文\r\n被告王大明犯詐欺罪，處有期徒刑一年。");
        Assert.Equal(fetches + 1, _world.Server.Asked.Count(a => a.Operation == "JDoc"));
        Assert.Equal([id], await _world.FindAsync("王大明"));

        _world.Clock.Advance(TimeSpan.FromDays(7));
        await ChangeAsync(text: null);
        Assert.Null(await _world.DocumentAsync(JudgmentWorld.First));
        Assert.Empty(await _world.FindAsync("王大明"));
        Assert.Equal(["document_key", "reason", "removed_at", "tombstone"], Assert.Single(_world.Cloud.Facts).Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(_world.Cloud.Names, n => n.StartsWith("pages/", StringComparison.Ordinal) || n.StartsWith("pending/", StringComparison.Ordinal));

        _world.Clock.Advance(TimeSpan.FromDays(7));
        await ChangeAsync(JudgmentWorld.Text);
        Assert.Equal([id], await _world.FindAsync("張文華"));
    }

    // Between the reading's save and its facts, another task finds the judgment withdrawn and removes all of it, by the same instant of its clock.
    [Fact]
    public async Task Facts_that_come_after_the_withdrawal_are_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await _world.CollectAsync();
        async Task WithdrawAsync()
        {
            _world.Server.Texts.Remove(JudgmentWorld.First);
            var now = _world.Clock.GetUtcNow();
            var page = new PageReceipt(JudgmentWorld.IdOf(JudgmentWorld.First), "https://court.example.test/1", PageStatus.Pending, now);
            await _world.Store.QueueAsync([new JudgmentRequest(JudgmentId.Parse(JudgmentWorld.First), page, PageFetcher.Job(page))], now.AddTicks(1), ct);
            Assert.Equal(new JobOutcome.Done(), await _world.RunAsync(JudgmentWorld.First));
            Assert.Null(await _world.DocumentAsync(JudgmentWorld.First));
        }
        _world.Cloud.First = ("facts", WithdrawAsync);

        Assert.Equal(new JobOutcome.Done(), await _world.RunAsync(JudgmentWorld.First));

        Assert.Null(await _world.DocumentAsync(JudgmentWorld.First));
        Assert.Contains("tombstone", Assert.Single(_world.Cloud.Facts).Keys);
        Assert.Empty(await _world.FindAsync("張文華"));
        Assert.False(_world.Marked(JudgmentWorld.First));
    }

    // The process stops at each write of a withdrawal: the task run again leaves no text and no fact, and no day waits for its marker.
    [Fact]
    public async Task A_withdrawal_stopped_anywhere_is_completed_by_the_next_attempt()
    {
        for (var stopped = 0; stopped < 4; stopped++)
        {
            using var world = new JudgmentWorld();
            world.Server.Changed["2026-12-09"] = [JudgmentWorld.First];
            await world.CollectAsync();
            world.Cloud.ChangesLeft = stopped;
            Assert.IsType<JobOutcome.Retry>(await world.RunAsync(JudgmentWorld.First));
            world.Cloud.ChangesLeft = null;

            // Stopped between the document and its marker: the marker is the sweep's.
            var outcome = await world.RunAsync(JudgmentWorld.First, 1);
            Assert.Equal(stopped == 3 ? new JobOutcome.Retry("PAGE_NOT_WRITTEN") : new JobOutcome.Done(), outcome);

            Assert.Null(await world.DocumentAsync(JudgmentWorld.First));
            Assert.Contains("tombstone", Assert.Single(world.Cloud.Facts).Keys);
            Assert.Equal((new DateOnly(2026, 12, 9), 0), await world.CollectAsync() is var run ? (run.Coverage?.Through, run.Waiting) : default);
            world.Clock.Advance(PageReceiver.MaxAge + Aml.Infra.PublicTextReading.GoogleCloud.Pages.CloudPageStore.AbandonedAfter + TimeSpan.FromTicks(1));
            await world.Sweeper.SweepAsync(TestContext.Current.CancellationToken);
            Assert.False(world.Marked(JudgmentWorld.First));
        }
    }
}
