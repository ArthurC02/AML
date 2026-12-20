using Aml.Core.Cases;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// The ANALYZE_CASE job on SQLite: invalid input dead-lettered at once, duplicates not queued. The job table and batch
/// controls themselves: Integration/Host/BatchControlTests.
/// </summary>
[Integration(typeof(CaseAnalysisJob))]
public sealed class CaseAnalysisJobTests : ServiceTestBase
{
    private static BatchItemRequest Item(string file) => new("s1", "e1", new Dictionary<string, string> { [file] = "" });

    [Fact]
    public async Task Invalid_input_dead_letters_at_once_and_duplicates_are_not_queued()
    {
        var ct = TestContext.Current.CancellationToken;
        var cases = new CaseService(new CaseStore(_db), TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs));
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(cases, FakeCaseInputFiles.Unusable));
        var batch = Batches();

        var b = await batch.SubmitAsync([Item("a.txt")], ct);
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.DeadLetter, CaseAnalysisJob.InvalidInput, 1), (item.Status, item.ErrorCode, item.AttemptCount));

        var again = await batch.SubmitAsync([Item("a.txt")], ct);
        Assert.Equal((0, new IdempotencyKey("ANALYZE_CASE:2:e1:s1")), (again.Queued, Assert.Single(again.Duplicates)));

        // A ':' inside a ref does not make two alerts read as one.
        var colons = await batch.SubmitAsync([new BatchItemRequest("c", "a:b", Item("a.txt").Files), new BatchItemRequest("b:c", "a", Item("a.txt").Files)], ct);
        Assert.Equal((2, 0), (colons.Queued, colons.Duplicates.Count));

        // The way forward: the fixed files create the Case directly; no Case row was left behind.
        var files = GoldenCaseFiles.Read("GC-11");
        var (created, inserted) = await cases.CreateOrGetAsync("s1", new TriggerEventId("e1"), TxtCaseReader.ReadFiles(files), ct, files);
        Assert.Equal((true, 1), (inserted, created.CurrentRevision));
    }
}
