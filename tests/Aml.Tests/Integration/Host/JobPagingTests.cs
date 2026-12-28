using Aml.Infra.Jobs;
using Aml.Services.Host;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Dapper;

namespace Aml.Tests.Integration.Host;

[Integration(typeof(BatchService), typeof(JobStore))]
public sealed class JobPagingTests : ServiceTestBase
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_of_batch_items_is_read_in_index_order_without_sorting(bool allStatuses)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var c = await _db.OpenAsync(ct);
        var plan = (await c.QueryAsync<(long Id, long Parent, long NotUsed, string Detail)>("EXPLAIN QUERY PLAN " + _db.Sql["Job.ListItems"], new
        {
            batchId = "b1",
            allStatuses,
            statuses = Statuses,
            afterAt = "2026-11-04T00:00:00.0000000+00:00",
            afterId = "j1",
            limit = 50,
        })).Select(r => r.Detail).ToList();
        Assert.Equal(["SEARCH job USING INDEX ix_job_batch_order (batch_id=?)"], plan);
    }

    private static readonly string[] Statuses = ["PENDING", "FAILED"];

    [Fact]
    public async Task Batch_items_page_oldest_first_and_filter_by_view_or_status()
    {
        var ct = TestContext.Current.CancellationToken;
        var batch = Batches();
        string[] ids = ["j0", "j1", "j2", "j3", "j4"];
        int[] seconds = [0, 1, 2, 2, 3];
        foreach (var (id, s) in ids.Zip(seconds))
            await _jobs.EnqueueAsync(id, "T", "b1", id, "{}", T0.AddSeconds(s), ct);
        await using (var conn = await _db.OpenAsync(ct))
            await conn.ExecuteAsync("UPDATE job SET status = 'SUCCEEDED' WHERE job_id = 'j0'; UPDATE job SET status = 'DEAD_LETTER' WHERE job_id = 'j3';");

        Task<List<string>> All(BatchView view, JobStatus? status = null) => PagedAsync(batch, BatchService.StatusesToList(view, status), ct);
        Assert.Equal(ids, await All(BatchView.Every));
        Assert.Equal(["j1", "j2", "j3", "j4"], await All(BatchView.NotYetSucceeded));
        Assert.Equal(["j3"], await All(BatchView.Every, JobStatus.DeadLetter));
        Assert.Null(await batch.GetAsync(new("unknown"), ct));
    }

    private static async Task<List<string>> PagedAsync(BatchService batch, IReadOnlyCollection<JobStatus>? statuses, CancellationToken ct)
    {
        var seen = new List<string>();
        (DateTimeOffset, string)? after = null;
        while (true)
        {
            var page = (await batch.GetAsync(new("b1"), ct, statuses, new(2, after)))!;
            Assert.InRange(page.Items.Count, 1, 2);
            Assert.Equal((3, 0, 1, 1), (page.Pending, page.Running, page.Succeeded, page.DeadLetter));
            seen.AddRange(page.Items.Select(i => i.JobId.ToString()));
            if (page.NextPageToken is null) return seen;
            Assert.True(PageToken.TryDecode(page.NextPageToken, out var key));
            after = key;
        }
    }
}
