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

    private static string Profile(string id, params string[] urls) =>
        ListSearchFiles.Profile(id, [Name], []) + "來源:\n編號\t來源\t日期\n" + string.Concat(urls.Select((url, i) => $"{i + 1}\t某報 ({url})\t-\n"));

    private static Dictionary<string, string> Files(params string[] urls) =>
        new(ListSearchFiles.Case(Name, tableRows: ["701"])) { [ListSearchFiles.FileName("701")] = Profile("701", urls) };

    private static CaseUpload Upload(IReadOnlyDictionary<string, string> files, params string[] named) =>
        new(files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetBytes(f.Value)), PageUrls: named);

    private async Task<CaseId> CreateAsync(CaseUpload upload)
    {
        var created = await Intake().CreateAsync(new(new("c-1"), "s-1", new("e-1")), upload, Ct);
        await Worker().RunOnceAsync(Ct);
        return created.CaseId;
    }

    private async Task ReanalyzeAsync(CaseId caseId, CaseUpload upload)
    {
        await Intake().ReanalyzeAsync(caseId, upload, Ct);
        await Worker().RunOnceAsync(Ct);
    }

    private static IEnumerable<(string Key, LegalStage Stage)> Stages(AnalysisRecord revision) =>
        revision.Result.Alerts.Select(a => (a.Profile.ProfileKey.ToString(), a.Conditions[0].LegalStage));

    [Fact]
    public async Task The_urls_of_a_profile_are_read_with_the_named_ones_and_the_article_comes_to_the_profile_as_one_new_revision()
    {
        Serve(1, 2);

        var caseId = await CreateAsync(Upload(Files(Url(1), "http://news.example.test:8080/broken"), Url(2), Url(1)));

        Assert.Equal([(Id(2), Pending), (Id(1), Pending)], Requested(await RevisionAsync(caseId, 1)));
        Assert.Equal([("DJ:701", LegalStage.Unknown)], Stages(await RevisionAsync(caseId, 1)));

        var done = await RunUntilDoneAsync(Worker(), caseId);

        Assert.Equal((JobStatus.Succeeded, 2), (done.Status, done.AnalysisRevision));
        var second = await RevisionAsync(caseId, 2);
        Assert.Equal([(Id(2), Pinned), (Id(1), Pinned)], Requested(second));
        Assert.Equal([("DJ:701", LegalStage.Indicted), ($"WEB:{Id(2)}-1", LegalStage.Indicted)], Stages(second));
        Assert.Equal([Id(2)], Read(second));
    }

    [Fact]
    public async Task A_profile_the_list_search_found_has_its_urls_read_too()
    {
        await ImportAsync(("702", Profile("702", Url(1))));

        var caseId = await CreateAsync(Upload(ListSearchFiles.Case(Name)) with { SearchList = true });

        Assert.Equal([(Id(1), Pending)], Requested(await RevisionAsync(caseId, 1)));
    }

    [Fact]
    public async Task An_article_not_read_leaves_the_profile_as_without_it_and_one_behind_a_login_is_never_submitted()
    {
        var caseId = await CreateAsync(Upload(Files(Url(1), BehindLogin)));
        Assert.Equal([(Id(1), Pending), (DocumentId.Of(BehindLogin), " DOCUMENT_NOT_READ")], Requested(await RevisionAsync(caseId, 1)));

        await RunUntilDoneAsync(Worker(), caseId);

        var second = await RevisionAsync(caseId, 2);
        Assert.Equal([(Id(1), "REFUSED DOCUMENT_NOT_READ"), (DocumentId.Of(BehindLogin), " DOCUMENT_NOT_READ")], Requested(second));
        Assert.Equal([("DJ:701", LegalStage.Unknown)], Stages(second));
        Assert.Null(await _documents.GetAsync(DocumentId.Of(BehindLogin), Ct));
    }

    [Fact]
    public async Task Each_reanalysis_reads_the_urls_of_its_new_files_though_the_cases_earlier_job_has_ended()
    {
        Serve(1, 2);
        var caseId = await CreateAsync(Upload(Files(Url(1))));
        await RunUntilDoneAsync(Worker(), caseId);

        await ReanalyzeAsync(caseId, Upload(Files(Url(1), Url(2))));

        Assert.Equal([(Id(1), Pinned), (Id(2), Pending)], Requested(await RevisionAsync(caseId, 3)));
        Assert.Equal((JobStatus.Succeeded, 4), ((await RunUntilDoneAsync(Worker(), caseId)).Status, await CurrentRevisionAsync(caseId)));
        Assert.Equal([(Id(1), Pinned), (Id(2), Pinned)], Requested(await RevisionAsync(caseId, 4)));
    }

    [Fact]
    public async Task The_pages_a_reanalysis_asked_for_while_the_earlier_ones_were_read_are_all_pinned_on_its_input()
    {
        Serve(1, 2);
        var caseId = await CreateAsync(Upload(Files(Url(1))));

        await HoldAsync(JobTypes.PinCaseDocuments);
        await ReanalyzeAsync(caseId, Upload(Files(Url(1), Url(2))));
        await DueAsync(JobTypes.PinCaseDocuments, _clock.GetUtcNow());
        await RunUntilDoneAsync(Worker(), caseId);

        Assert.Equal([(Id(1), Pinned), (Id(2), Pinned)], Requested(await RevisionAsync(caseId, await CurrentRevisionAsync(caseId))));
    }

    [Fact]
    public async Task More_than_500_urls_of_one_case_are_all_waited_for()
    {
        Serve([.. Enumerable.Range(1, 501)]);
        var service = new CaseDocumentsService(_cases, new(_cases, _caseService, new TxtCaseReader()), _documents, new CaseDocumentsOptions { DocumentWait = TimeSpan.FromSeconds(1) }, _clock);
        var caseId = await CreateAsync(Upload(Files([.. Enumerable.Range(1, 501).Select(Url)])));
        await _documents.SubmitAsync([.. Enumerable.Range(1, 501).Select(Url)], transient: false, Ct);
        await HoldAsync(JobTypes.PinCaseDocuments);
        for (var claimed = 1; claimed > 0;) claimed = await Worker().RunOnceAsync(Ct);

        Assert.Equal(2, await service.RunAsync(await PayloadAsync(), NoWrite, lastAttempt: false, Ct));

        Assert.Equal(501, Requested(await RevisionAsync(caseId, 2)).Count(p => p.Outcome == Pinned));
    }
}
