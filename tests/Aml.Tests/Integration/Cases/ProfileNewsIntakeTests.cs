using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.Ports;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseIntake))]
public sealed class ProfileNewsIntakeTests : CaseDocumentsTestBase
{
    private const string BehindLogin = "https://global.factiva.com/redir/default.aspx?P=sa&AN=EXAMPLE000000000099";

    private CaseIntake Intake() =>
        new(new CaseInputGathering(_documents, _listService, new TxtCaseReader()), _documents, _service, _caseService, _storedCases, new BatchService(_jobs, _clock));

    private static string Profile(string id, params string[] urls) =>
        ListSearchFiles.Profile(id, [Name], []) + "來源:\n編號\t來源\t日期\n" + string.Concat(urls.Select((url, i) => $"{i + 1}\t某報 ({url})\t-\n"));

    private static Dictionary<string, string> Files(params string[] urls) =>
        new(ListSearchFiles.Case(Name, tableRows: ["701"])) { [ListSearchFiles.FileName("701")] = Profile("701", urls) };

    private static CaseUpload Upload(IReadOnlyDictionary<string, string> files, params string[] named) =>
        new(files.ToDictionary(f => f.Key, f => SentFile.Of(f.Value)), [], SearchList: false, PageUrls.Read(named));

    private async Task<CaseSummary> CreateAsync(CaseUpload upload) => (await Intake().CreateAsync("s-1", new TriggerEventId("e-1"), upload, Ct)).Taken!.Summary;

    private static IEnumerable<(string Key, LegalStage Stage)> Stages(AnalysisRecord revision) =>
        revision.Result.Alerts.Select(a => (a.Profile.ProfileKey.ToString(), a.Conditions[0].LegalStage));

    [Fact]
    public async Task The_urls_of_a_profile_are_read_with_the_named_ones_and_the_article_comes_to_the_profile_as_one_new_revision()
    {
        Serve(1, 2);

        var created = await CreateAsync(Upload(Files(Url(1), "http://news.example.test:8080/broken"), Url(2), Url(1)));

        Assert.Equal((1, new PageUrlCounts(0, 2, 0), "PENDING"), (created.CurrentRevision, created.PageUrls, created.DocumentPinning!.Status));
        Assert.Equal([("DJ:701", LegalStage.Unknown)], Stages(await RevisionAsync(created.CaseId, 1)));

        var done = await RunUntilDoneAsync(Worker(), created.CaseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        var second = await RevisionAsync(created.CaseId, 2);
        Assert.Equal([(Id(2), Pinned), (Id(1), Pinned)], Requested(second));
        Assert.Equal([("DJ:701", LegalStage.Indicted), ($"WEB:{Id(2)}-1", LegalStage.Indicted)], Stages(second));
        Assert.Equal([Id(2)], Read(second));
    }

    [Fact]
    public async Task A_profile_the_list_search_found_has_its_urls_read_too()
    {
        await ImportAsync(("702", Profile("702", Url(1))));

        var created = await CreateAsync(Upload(ListSearchFiles.Case(Name)) with { SearchList = true });

        Assert.Equal([(Id(1), Pending)], Requested(await RevisionAsync(created.CaseId, 1)));
    }

    [Fact]
    public async Task An_article_not_read_leaves_the_profile_as_without_it_and_one_behind_a_login_is_never_submitted()
    {
        var created = await CreateAsync(Upload(Files(Url(1), BehindLogin)));
        Assert.Equal(new PageUrlCounts(0, 1, 1), created.PageUrls);

        await RunUntilDoneAsync(Worker(), created.CaseId);

        var second = await RevisionAsync(created.CaseId, 2);
        Assert.Equal([(Id(1), "REFUSED DOCUMENT_NOT_READ"), (DocumentId.Of(BehindLogin), " DOCUMENT_NOT_READ")], Requested(second));
        Assert.Equal([("DJ:701", LegalStage.Unknown)], Stages(second));
        Assert.Null(await _documents.GetAsync(DocumentId.Of(BehindLogin), Ct));
    }

    [Fact]
    public async Task Each_reanalysis_reads_the_urls_of_its_new_files_though_the_cases_earlier_job_has_ended()
    {
        Serve(1, 2);
        var caseId = (await CreateAsync(Upload(Files(Url(1))))).CaseId;
        await RunUntilDoneAsync(Worker(), caseId);

        var (summary, _) = await Intake().ReanalyzeAsync(caseId, Upload(Files(Url(1), Url(2))), Ct);

        Assert.Equal((3, new PageUrlCounts(1, 1, 0), "PENDING"), (summary!.CurrentRevision, summary.PageUrls, summary.DocumentPinning!.Status));
        Assert.Equal((JobStatus.Succeeded, 4), ((await RunUntilDoneAsync(Worker(), caseId)).Status, await CurrentRevisionAsync(caseId)));
        Assert.Equal([(Id(1), Pinned), (Id(2), Pinned)], Requested(await RevisionAsync(caseId, 4)));
    }

    [Fact]
    public async Task A_job_still_waiting_takes_the_pages_a_reanalysis_asked_for_meanwhile()
    {
        Serve(1, 2);
        var caseId = (await CreateAsync(Upload(Files(Url(1))))).CaseId;

        await Intake().ReanalyzeAsync(caseId, Upload(Files(Url(1), Url(2))), Ct);
        var done = await RunUntilDoneAsync(Worker(), caseId);

        Assert.Equal((JobStatus.Succeeded, 3), (done.Status, done.AnalysisRevision));
        Assert.Equal([(Id(1), Pinned), (Id(2), Pinned)], Requested(await RevisionAsync(caseId, 3)));
    }

    [Fact]
    public async Task A_batch_items_profile_urls_are_read_with_its_named_ones()
    {
        BatchItemRequest[] items = [new("s-1", "e-1", Files(Url(1))), new("s-2", "e-2", ListSearchFiles.Case(Name))];

        await Intake().SubmitAsync(items, [PageUrls.Read([Url(2)]), PageUrls.None], Ct);
        await Worker().RunOnceAsync(Ct);

        var first = (await _jobs.GetByKeyAsync(CaseAnalysisJob.IdempotencyKey(items[0]), Ct))!.Value.Item;
        var second = (await _jobs.GetByKeyAsync(CaseAnalysisJob.IdempotencyKey(items[1]), Ct))!.Value.Item;
        Assert.Equal([(Id(2), Pending), (Id(1), Pending)], Requested(await RevisionAsync(first.CaseId!, 1)));
        Assert.Null((await RevisionAsync(second.CaseId!, 1)).Result.RequestedDocuments);
    }

    [Fact]
    public async Task More_than_500_urls_of_one_case_are_all_waited_for()
    {
        Serve([.. Enumerable.Range(1, 501)]);
        var service = new CaseDocumentsService(_jobs, _cases, new(_cases, _caseService, new TxtCaseReader()), _documents, new CaseDocumentsOptions { DocumentWait = TimeSpan.FromSeconds(1) }, _clock);
        var caseId = (await CreateAsync(Upload(Files([.. Enumerable.Range(1, 501).Select(Url)])))).CaseId;
        await _documents.SubmitAsync([.. Enumerable.Range(1, 501).Select(Url)], transient: false, Ct);
        await HoldAsync(JobTypes.PinCaseDocuments);
        for (var claimed = 1; claimed > 0;) claimed = await Worker().RunOnceAsync(Ct);

        Assert.Equal(2, await service.RunAsync(await PayloadAsync(), NoWrite, lastAttempt: false, Ct));

        Assert.Equal(501, Requested(await RevisionAsync(caseId, 2)).Count(p => p.Outcome == Pinned));
    }
}
