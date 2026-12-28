using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Judgments;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(JudgmentSettling), typeof(CloudDocumentStore), typeof(DocumentWork))]
public sealed class JudgmentSettlingTests : JudgmentCollectorTestBase
{
    [Fact]
    public async Task A_judgment_given_up_is_counted_until_a_later_run_has_it_read()
    {
        Changed(9, JudgmentWorld.First, JudgmentWorld.Second);
        Published(JudgmentWorld.First);
        _world.Server.Texts[JudgmentWorld.Second] = " ";
        await _world.CollectAsync();
        await _world.RunAsync(JudgmentWorld.First);
        await _world.RunAsync(JudgmentWorld.Second);
        Assert.Equal("NO_MAIN_TEXT", (await _world.DocumentAsync(JudgmentWorld.Second))!.Problem);

        Assert.Equal(Covered(9, 9, notRead: 1), Of((await _world.CollectAsync()).Coverage));
        Assert.Equal(2, _world.Cloud.Tasks.Count);

        Published(JudgmentWorld.Second);
        _world.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));
        Assert.Equal((DocumentStatus.Pending, 3), ((await _world.DocumentAsync(JudgmentWorld.Second))!.Status, _world.Cloud.Tasks.Count));
        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));

        await _world.RunAsync(JudgmentWorld.Second);
        Assert.Equal(Covered(9, 10), Of((await _world.CollectAsync()).Coverage));
    }

    [Fact]
    public async Task A_judgment_given_up_is_submitted_again_three_times_a_day_apart_and_stays_counted()
    {
        Changed(9, JudgmentWorld.First);
        _world.Server.Instead = operation => operation == "JDoc" ? new(System.Net.HttpStatusCode.InternalServerError) : null;
        await _world.CollectAsync();
        for (var day = 0; day < 5; day++)
        {
            Assert.Equal(1 + Math.Min(day, JudgmentSettling.MostAgain), _world.Cloud.Tasks.Count);
            await _world.RunAsync(JudgmentWorld.First, DocumentWork.JudgmentAttempts - 1);
            Assert.Equal(DocumentStatus.Failed, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);
            Assert.Equal(Covered(9, 9 + day, notRead: 1), Of((await _world.CollectAsync()).Coverage));
            _world.Clock.Advance(TimeSpan.FromDays(1));
            await _world.CollectAsync();
        }

        _world.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(Covered(16, 16), Of((await _world.CollectAsync()).Coverage));
        Assert.Empty((await _world.Progress.ReadAsync(Ct)).Progress!.Unread);
    }

    [Fact]
    public async Task A_judgment_that_never_settles_is_given_up_after_eight_days()
    {
        Changed(9, JudgmentWorld.First);
        Published(JudgmentWorld.First);
        await _world.CollectAsync();
        _world.Cloud.ChangesLeft = 1;
        await _world.RunAsync(JudgmentWorld.First);
        _world.Cloud.ChangesLeft = null;
        Assert.Equal(DocumentStatus.Read, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);
        _world.Clock.Advance(JudgmentSettling.WaitedFor - TimeSpan.FromTicks(1));
        Assert.Equal((null, 1), await _world.CollectAsync() is var before ? (before.Coverage, before.Waiting) : default);
        _world.Clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal((Covered(17, 17), 0), await _world.CollectAsync() is var after ? (Of(after.Coverage), after.Waiting) : default);
        Assert.Equal(new UnreadJudgment(JudgmentId.Parse(JudgmentWorld.First), December(9), GivenUp: true), Assert.Single((await _world.Progress.ReadAsync(Ct)).Progress!.Unread));
    }

    [Fact]
    public async Task A_judgment_waits_a_week_for_its_source_s_hours_and_then_fails()
    {
        Changed(9, JudgmentWorld.First);
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromHours(12));

        Assert.Equal(new JobOutcome.Retry("JUDGMENT_SOURCE_CLOSED"), await _world.RunAsync(JudgmentWorld.First, DocumentWork.JudgmentAttempts - 1));
        Assert.Equal(DocumentStatus.Pending, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);
        _world.Clock.Advance(TimeSpan.FromHours(13));
        Assert.Equal(new DocumentSweep(1, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        Assert.Equal(DocumentStatus.Pending, (await _world.DocumentAsync(JudgmentWorld.First))!.Status);

        _world.Clock.Advance(CloudDocumentStore.AbandonedAfter);
        Assert.Equal(new DocumentSweep(0, 1, 0), await _world.Sweeper.SweepAsync(Ct));
        var failed = (await _world.DocumentAsync(JudgmentWorld.First))!;
        Assert.Equal((DocumentStatus.Failed, JudgmentId.Parse(JudgmentWorld.First), false), (failed.Status, failed.JudgmentId, _world.Marked(JudgmentWorld.First)));
        Assert.True(JudgmentSettling.WaitedFor > DocumentReceiver.MaxAge + CloudDocumentStore.AbandonedAfter);
    }
}
