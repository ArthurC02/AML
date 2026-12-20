using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// An upload's named pages are pinned before its files are read (pipeline-api-and-batch.md#services): a page refused answers
/// PAGE_UNUSABLE without the files read; with the pages pinned, files the upload's own reading refuses are UploadRefused. SQLite.
/// </summary>
[Integration(typeof(CaseInputGathering))]
public sealed class CaseInputGatheringTests : ServiceTestBase
{
    private const string Unknown = "0000000000000000000000000000000000000000000000000000000000000000";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_upload_naming_a_refused_page_is_refused_before_its_files_are_read(bool namesUnknownPage)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var pages = new LocalPages(new PageStore(_db), (url, _) => throw new InvalidOperationException("nothing is fetched"), clock);
        var casePages = new CasePagesService(_jobs, _cases, _caseService, pages, new TxtCaseReader(), new CasePagesOptions(), clock);
        var gathering = new CaseInputGathering(pages, _listService, casePages, new TxtCaseReader());
        var read = false;
        var upload = new CaseUpload(_ =>
        {
            read = true;
            return Task.FromResult<IReadOnlyDictionary<string, byte[]>?>(null);
        }, namesUnknownPage ? [Unknown] : [], SearchList: false, PageUrls.None);

        var refusal = Assert.IsType<IntakeOutcome<GatheredInput, IntakeRefusal>.Refused>(await gathering.GatherAsync(upload, ct)).Refusal;

        Assert.Equal(!namesUnknownPage, read);
        if (!namesUnknownPage) Assert.IsType<UploadRefused>(refusal);
        if (!namesUnknownPage) return;
        var pagesRefused = Assert.IsType<PagesRefused>(refusal);
        Assert.Equal([new UnusablePage(Unknown, "NOT_FOUND", null)], pagesRefused.Unusable);
        Assert.Empty(pagesRefused.NotReady);
    }
}
