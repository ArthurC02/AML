using System.Security.Cryptography;
using System.Text;
using Aml.Infra.PublicTextReading.GoogleCloud.Fetch;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using static Aml.Tests.Wait;

namespace Aml.Tests.Resilience.PublicTextReading;

[Resilience(typeof(BucketSiteTurns))]
public sealed class BucketSiteTurnsTests : SiteTurnsTestBase
{
    [Theory]
    [InlineData(BucketSiteTurns.Tries - 1, true)]
    [InlineData(BucketSiteTurns.Tries, false)]
    public async Task A_turn_lost_to_others_is_tried_for_a_bounded_number_of_times(int lost, bool taken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        List<Task> others = [];
        Task AnotherAsync()
        {
            others.Add(Instance().TakeAsync(Site, Second, gapKnown: true, end.Token));
            if (others.Count < lost) _cloud.First = ("write sites/", AnotherAsync);
            return Task.CompletedTask;
        }
        _cloud.First = ("write sites/", AnotherAsync);

        var took = Instance().TakeAsync(Site, Second, gapKnown: true, Ct);
        if (taken) await WaitedOutAsync(took, lost * 1.5 * Second, waiting: lost);

        Assert.Equal((taken, lost), (await took.WaitAsync(Hang, Ct), others.Count));
        await end.CancelAsync();
    }

    private async Task WaitedOutAsync(Task<bool> took, TimeSpan wait, int waiting)
    {
        Assert.True(SpinWait.SpinUntil(() => _clock.TimersPending == waiting, Hang));
        _clock.Advance(wait - TimeSpan.FromMilliseconds(1));
        Assert.False(took.IsCompleted);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(await took.WaitAsync(Hang, Ct));
    }

    [Fact]
    public async Task A_gap_the_site_asked_for_holds_until_a_request_that_knows_another()
    {
        Assert.True(await Instance().TakeAsync(Site, 5 * Second, gapKnown: true, Ct));
        foreach (var (known, wait) in new[] { (false, 5.5), (false, 5.5), (true, 5.5), (true, 1.5) })
            await WaitedOutAsync(Instance().TakeAsync(Site, Second, known, Ct), wait * Second, waiting: 1);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_turn_further_away_than_a_fetch_may_wait_is_refused_and_not_reserved(long ticksPast, bool taken)
    {
        Assert.True(await Instance().TakeAsync(Site, Second, gapKnown: true, Ct));
        var gap = BucketSiteTurns.MaxWait - BucketSiteTurns.Slack + TimeSpan.FromTicks(ticksPast);

        var took = Instance().TakeAsync(Site, gap, gapKnown: true, Ct);
        await RunAsync(TimeSpan.FromSeconds(10), took);

        Assert.Equal((taken, taken ? 2 : 1), (await took, _cloud.Landed.Count(l => l.StartsWith("write", StringComparison.Ordinal))));
    }

    private async Task StoredAsync(string turn) => Assert.NotNull(await new ObjectBucket(_cloud.Api(), Settings.Bucket).WriteAsync(
        new("sites/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Site))), Encoding.UTF8.GetBytes(turn)), over: null, Ct));

    private static string TurnOf(DateTimeOffset until, string gap) => $$"""{"Until":"{{until:O}}","Gap":"{{gap}}","By":"00000000-0000-0000-0000-000000000001"}""";

    public static TheoryData<string> NoTurns => new()
    {
        "not JSON",
        "null",
        TurnOf(DateTimeOffset.MaxValue, "00:00:01"),
        TurnOf(T0, "10675199.02:48:05.4775807"),
    };

    [Theory]
    [MemberData(nameof(NoTurns))]
    public async Task An_object_that_no_instance_can_have_written_does_not_block_its_site(string stored)
    {
        await StoredAsync(stored);

        Assert.True(await Instance().TakeAsync(Site, Second, gapKnown: false, Ct).WaitAsync(Hang, Ct));
        await WaitedOutAsync(Instance().TakeAsync(Site, Second, gapKnown: true, Ct), 1.5 * Second, waiting: 1);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task A_turn_far_ahead_is_kept_as_long_as_an_instance_can_have_reserved_it(long ticksPast, bool taken)
    {
        await StoredAsync(TurnOf(T0 + TimeSpan.FromMinutes(3) + TimeSpan.FromTicks(ticksPast), "00:00:01"));

        Assert.Equal(taken, await Instance().TakeAsync(Site, Second, gapKnown: true, Ct).WaitAsync(Hang, Ct));
        Assert.Equal(taken ? 2 : 1, _cloud.Landed.Count(l => l.StartsWith("write", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_stopped_instance_costs_only_the_turn_it_had_reserved()
    {
        Assert.True(await Instance().TakeAsync(Site, Second, gapKnown: true, Ct));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var stopped = Instance().TakeAsync(Site, Second, gapKnown: true, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);

        await WaitedOutAsync(Instance().TakeAsync(Site, Second, gapKnown: true, Ct), 3 * Second, waiting: 1);
    }

    [Fact]
    public async Task A_site_s_object_is_named_by_its_hash_and_carries_the_time_its_deletion_counts_from()
    {
        Assert.True(await Instance().TakeAsync("News.example.test:8080", Second, gapKnown: true, Ct));

        var name = Assert.Single(_cloud.Names);
        Assert.Equal("sites/" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("news.example.test:8080"))), name);
        Assert.Equal(T0 + BucketSiteTurns.Slack, DateTimeOffset.Parse(_cloud.CustomTimeOf(name)!, System.Globalization.CultureInfo.InvariantCulture));
    }
}
