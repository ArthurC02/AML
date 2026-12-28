using System.Runtime.CompilerServices;
using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PublicTextReading.Documents;
using Aml.Services.Search;

namespace Aml.Tests.Architecture.Cases;

[Architecture(typeof(CaseSearchJob))]
public sealed class SearchDocumentWaitTests : SearchJobTestBase
{
    private sealed class Waiting(LocalDocuments inner) : IPublicDocuments
    {
        public Func<Task> DuringWait { get; set; } = () => Task.CompletedTask;

        public List<TimeSpan> Waits { get; } = [];

        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => inner.SubmitAsync(canonicalUrls, ct);

        public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => inner.GetAsync(documentId, ct);

        public async IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait, [EnumeratorCancellation] CancellationToken ct)
        {
            Waits.Add(wait);
            await DuringWait();
            await foreach (var document in inner.GetAllAsync(documentIds, TimeSpan.Zero, ct)) yield return document;
        }
    }

    private readonly Waiting _waiting;

    public SearchDocumentWaitTests() => _waiting = new(_documents);

    private CaseSearchJob WaitingFor(FakeWebSearch provider) => Job(new(provider) { Documents = _waiting, Options = new SearchOptions() });

    [Fact]
    public async Task A_run_whose_documents_settle_within_the_wait_completes_in_one_attempt()
    {
        _waiting.DuringWait = () => FetchQueuedAsync(Page);
        var searches = WaitingFor(FakeWebSearch.Finding(Page));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        Assert.Equal(2, await RunAsync(searches, run));

        Assert.Equal([TimeSpan.FromSeconds(30)], _waiting.Waits);
        Assert.Equal(("ALLOWED", "PINNED"), Outcome((await StoredAsync(run)).Results![0]));
    }

    [Fact]
    public async Task A_document_read_within_a_day_is_reused_without_a_fetch()
    {
        await ReadAsync(Page);
        _clock.Advance(TimeSpan.FromHours(23));
        var searches = Finding(Page);
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;

        Assert.Equal(2, await Worker(searches).RunOnceAsync(Ct));

        var done = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, 2, 1), (done.Status, done.Revision, await CountAsync("job WHERE job_type = 'FETCH_PAGE'")));
    }

    [Fact]
    public async Task Past_the_run_s_wait_the_attempt_asks_for_its_only_document_with_no_wait()
    {
        var searches = WaitingFor(FakeWebSearch.Finding(Page));
        var run = (await searches.SubmitAsync(await CaseAsync(), Ct))!;
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run));
        _clock.Advance(TimeSpan.FromMinutes(60));

        await RunAsync(searches, run);

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.Zero], _waiting.Waits);
        Assert.Equal(("ALLOWED", "DOCUMENT_NOT_SETTLED"), Outcome((await StoredAsync(run)).Results![0]));
    }

    [Fact]
    public async Task A_run_waits_for_its_documents_until_MaxWait_after_its_search_and_then_no_more()
    {
        var caseId = await CaseAsync();
        await ReadAsync(Page);
        var searches = WaitingFor(FakeWebSearch.Finding(Page, OtherPage));
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run));
        _clock.Advance(TimeSpan.FromMinutes(60) - TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run));
        Assert.Equal(SearchRunStatus.Waiting, (await StoredAsync(run)).Status);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, await RunAsync(searches, run));

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30), TimeSpan.Zero], _waiting.Waits);
        var done = await StoredAsync(run);
        Assert.Equal([("ALLOWED", "PINNED"), ("ALLOWED", "DOCUMENT_NOT_SETTLED")], done.Results!.Take(2).Select(Outcome));
        Assert.Equal((SearchRunStatus.Completed, DocumentStatus.Pending), (done.Status, done.Results![1].DocumentStatus));
        Assert.DoesNotContain(FoundFile(OtherPage), (await _cases.LatestInputAsync(caseId, Ct))!.Keys);
    }

    [Fact]
    public async Task A_document_past_the_transient_bound_ends_the_run_as_not_read_and_repeats_no_query()
    {
        var caseId = await CaseAsync();
        var provider = FakeWebSearch.Finding(Page);
        var searches = WaitingFor(provider);
        var run = (await searches.SubmitAsync(caseId, Ct))!;
        await Assert.ThrowsAsync<DocumentsPendingException>(() => RunAsync(searches, run));
        await FetchQueuedAsync(Page);
        var asked = provider.Queries.Count;
        _clock.Advance(DocumentReceiver.TransientFor);
        await _documents.SubmitAsync([OtherPage], transient: true, Ct);

        Assert.Equal(2, await RunAsync(searches, run));

        Assert.Equal(new LatestSearch(run.SearchId, 1), (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Result.LatestSearch);
        var done = await StoredAsync(run);
        Assert.Equal((SearchRunStatus.Completed, ("ALLOWED", "DOCUMENT_NOT_READ"), (DocumentStatus?)null, asked),
            (done.Status, Outcome(done.Results![0]), done.Results[0].DocumentStatus, provider.Queries.Count));
    }
}
