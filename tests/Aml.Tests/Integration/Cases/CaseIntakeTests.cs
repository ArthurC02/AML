using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// A batch's named pages are pinned at submission for the whole batch (pipeline-api-and-batch.md#rest-resources): one page
/// that cannot be pinned refuses every item, before any URL is submitted or any job queued. SQLite; invented names.
/// </summary>
[Integration(typeof(CaseIntake))]
public sealed class CaseIntakeTests : ServiceTestBase
{
    private readonly ManualTimeProvider _clock = new(T0);

    [Fact]
    public async Task A_batch_naming_a_page_still_pending_and_an_unknown_one_is_refused_whole_and_queues_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var pages = new LocalPages(new PageStore(_db), (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", null, null, null, PageProblems.RobotsDisallowed)), _clock);
        const string pendingUrl = "https://news.example.test/a/1", urlOfItem = "https://news.example.test/a/2";
        await pages.SubmitAsync([pendingUrl], transient: false, ct);
        var pending = PageId.Of(pendingUrl).ToString();
        var unknown = new string('0', 64);
        var casePages = new CasePagesService(_jobs, _cases, _caseService, pages, new TxtCaseReader(), new CasePagesOptions(), _clock);
        var intake = new CaseIntake(new CaseInputGathering(pages, _listService, casePages, new TxtCaseReader()), _caseService, _storedCases, new BatchService(_jobs, _clock), casePages);
        BatchItemRequest[] items =
        [
            new("s-1", "e-1", ListSearchFiles.Case("張文華"), [pending], PageUrls: [urlOfItem]),
            new("s-2", "e-2", ListSearchFiles.Case("張文華"), [unknown]),
        ];

        var result = await intake.SubmitAsync(items, [PageUrls.Read([urlOfItem]), PageUrls.None], ct);

        var refused = Assert.IsType<IntakeOutcome<BatchSubmitted, PagesRefused>.Refused>(result).Refusal;
        Assert.Equal([new UnusablePage(unknown, "NOT_FOUND", null)], refused.Unusable);
        Assert.Equal([pending], refused.NotReady);
        foreach (var item in items) Assert.Null(await _jobs.GetByKeyAsync(CaseAnalysisJob.IdempotencyKey(item), ct));
        Assert.Null(await pages.GetAsync(PageId.Of(urlOfItem), ct));
    }
}
