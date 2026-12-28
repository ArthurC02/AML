using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalysisJob))]
public sealed class CaseAnalysisJobTests : ServiceTestBase
{
    private static BatchItemRequest Item(string file) => new("s1", "e1", new Dictionary<string, string> { [file] = "" });

    [Fact]
    public async Task Invalid_input_dead_letters_at_once_and_its_item_may_be_submitted_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var cases = TestCases.Service(_cases, TimeProvider.System);
        var dispatcher = new JobDispatcher(_jobs, new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(cases, FakeCaseInputFiles.Unusable));
        var batch = Batches();

        var b = await batch.SubmitAsync([Item("a.txt")], ct);
        Assert.Equal(1, await dispatcher.RunOnceAsync(ct));
        var item = (await batch.GetAsync(b.BatchId, ct))!.Items[0];
        Assert.Equal((JobStatus.DeadLetter, CaseAnalysisJob.InvalidInput, 1), (item.Status, item.ErrorCode, item.AttemptCount));

        var files = GoldenCaseFiles.Read("GC-11");
        var fixedItem = new BatchItemRequest("s1", "e1", files);
        var again = await batch.SubmitAsync([fixedItem], ct);
        Assert.Equal((1, 0), (again.Queued, again.Duplicates.Count));
        Assert.Equal(0, await batch.RerunAsync(b.BatchId, ct));
        await AssertDeadWithoutItsPayloadAsync(item, b, ct);

        var waiting = Assert.Single((await batch.SubmitAsync([fixedItem], ct)).Duplicates);
        Assert.Equal((again.BatchId, JobStatus.Pending), (waiting.BatchId, waiting.Status));
        Assert.Equal(1, await new JobDispatcher(_jobs, new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(cases, new TxtCaseReader())).RunOnceAsync(ct));
        var done = Assert.Single((await batch.SubmitAsync([fixedItem], ct)).Duplicates);
        Assert.Equal((again.BatchId, JobStatus.Succeeded), (done.BatchId, done.Status));
        await AssertSameItemWithinOneBatchIsADuplicateAsync(batch, ct);
    }

    private async Task AssertDeadWithoutItsPayloadAsync(JobItem item, BatchSubmitted b, CancellationToken ct)
    {
        var batch = Batches();
        var dead = Assert.Single((await batch.GetAsync(b.BatchId, ct))!.Items);
        Assert.Equal((item.JobId, JobStatus.DeadLetter, CaseAnalysisJob.InvalidInput, (IdempotencyKey?)null), (dead.JobId, dead.Status, dead.ErrorCode, dead.IdempotencyKey));
        await using var c = await _db.OpenAsync(ct);
        Assert.Null(await c.QuerySingleAsync<string?>("SELECT payload FROM job WHERE job_id = @id", new { id = item.JobId.ToString() }));
    }

    private static async Task AssertSameItemWithinOneBatchIsADuplicateAsync(BatchService batch, CancellationToken ct)
    {
        var twice = new BatchItemRequest("s2", "e2", Item("a.txt").Files);
        var both = await batch.SubmitAsync([twice, twice], ct);
        var first = Assert.Single((await batch.GetAsync(both.BatchId, ct))!.Items);
        Assert.Equal((1, new BatchDuplicate(new("ANALYZE_CASE:2:e2:s2"), both.BatchId, first.JobId, JobStatus.Pending)), (both.Queued, Assert.Single(both.Duplicates)));

        var colons = await batch.SubmitAsync([new BatchItemRequest("c", "a:b", Item("a.txt").Files), new BatchItemRequest("b:c", "a", Item("a.txt").Files)], ct);
        Assert.Equal((2, 0), (colons.Queued, colons.Duplicates.Count));
    }
}
