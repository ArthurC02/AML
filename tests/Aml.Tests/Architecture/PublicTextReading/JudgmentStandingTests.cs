using System.Net;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Documents;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Judgments;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(CloudDocumentStore), typeof(JudgmentSettling))]
public sealed class JudgmentStandingTests : JudgmentCollectorTestBase
{
    public enum Case { NotStored, Pending, FactsDue, Read, NoMainText, Failed, FactsToRemove, Withdrawn }

    private const int LastTry = DocumentWork.JudgmentAttempts - 1;

    [Theory]
    [InlineData(Case.NotStored, JudgmentState.Settled)]
    [InlineData(Case.Pending, JudgmentState.Waiting)]
    [InlineData(Case.FactsDue, JudgmentState.Waiting)]
    [InlineData(Case.Read, JudgmentState.Settled)]
    [InlineData(Case.NoMainText, JudgmentState.Unread)]
    [InlineData(Case.Failed, JudgmentState.Unread)]
    [InlineData(Case.FactsToRemove, JudgmentState.Waiting)]
    [InlineData(Case.Withdrawn, JudgmentState.Settled)]
    public async Task A_judgment_stands_as_its_document_says(Case stored, JudgmentState state)
    {
        if (stored != Case.NotStored) await SubmittedAsync(stored);
        if (stored is not (Case.NotStored or Case.Pending)) await RunAsync(stored);

        var standing = await StandingAsync();

        var since = state switch { JudgmentState.Waiting => JudgmentWorld.T0, JudgmentState.Unread => JudgmentWorld.T0 + TimeSpan.FromMinutes(1), _ => default };
        Assert.Equal(new JudgmentStanding(JudgmentId.Parse(JudgmentWorld.First), state, since), standing);
    }

    private async Task SubmittedAsync(Case stored)
    {
        Changed(9, JudgmentWorld.First);
        if (stored is Case.Read or Case.FactsDue) Published(JudgmentWorld.First);
        if (stored == Case.NoMainText) _world.Server.Texts[JudgmentWorld.First] = " ";
        if (stored == Case.Failed) SourceFails();
        await _world.CollectAsync();
    }

    private async Task RunAsync(Case stored)
    {
        _world.Clock.Advance(TimeSpan.FromMinutes(1));
        if (stored is Case.FactsDue or Case.FactsToRemove) _world.Cloud.ChangesLeft = 1;
        await _world.RunAsync(JudgmentWorld.First, stored == Case.Failed ? LastTry : 0);
        _world.Cloud.ChangesLeft = null;
    }

    private void SourceFails() => _world.Server.Instead = operation => operation == "JDoc" ? new(HttpStatusCode.InternalServerError) : null;

    private async Task StoppedAfterItsMarkerAsync()
    {
        _world.Cloud.First = ("write documents/", () => { _world.Cloud.ChangesLeft = 0; return Task.CompletedTask; });
        await Assert.ThrowsAsync<InvalidOperationException>(_world.CollectAsync);
        _world.Cloud.ChangesLeft = null;
    }

    private async Task<JudgmentStanding> StandingAsync() => Assert.Single(await _world.Store.StandingAsync([JudgmentId.Parse(JudgmentWorld.First)], Ct));

    [Fact]
    public async Task A_judgment_whose_new_request_stopped_after_its_marker_stays_given_up_until_it_is_submitted_again_and_read()
    {
        await SubmittedAsync(Case.Failed);
        await RunAsync(Case.Failed);
        await _world.CollectAsync();
        _world.Clock.Advance(TimeSpan.FromDays(1));
        await StoppedAfterItsMarkerAsync();

        Assert.Equal((JudgmentState.Unread, true), ((await StandingAsync()).State, _world.Marked(JudgmentWorld.First)));
        _world.Clock.Advance(IDocumentTasks.StrandedAfter);
        Assert.Equal(new DocumentSweep(1, 0, 0), await _world.Sweeper.SweepAsync(Ct));
        await _world.RunAsync(JudgmentWorld.First);
        Assert.Equal((DocumentStatus.Failed, false), ((await _world.DocumentAsync(JudgmentWorld.First))!.Status, _world.Marked(JudgmentWorld.First)));
        Assert.Equal(Covered(9, 10, notRead: 1), Of((await _world.CollectAsync()).Coverage));

        _world.Server.Instead = _ => null;
        Published(JudgmentWorld.First);
        _world.Clock.Advance(TimeSpan.FromDays(1));
        await _world.CollectAsync();
        await _world.RunAsync(JudgmentWorld.First);
        Assert.Equal(Covered(9, 11), Of((await _world.CollectAsync()).Coverage));
    }
}
