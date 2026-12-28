using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases;
using Aml.Services.Jobs;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService), typeof(AnalysisLineage))]
public sealed class ReusedReadingTests : CaseDocumentsTestBase
{
    private const string Text = "被告李小明涉嫌詐欺，警方約談到案後依詐欺罪嫌移送地檢署偵辦。\n同案的" + Name + "亦遭約談。";

    private static FakeNewsModel? Model(string? version) =>
        version is null ? null : new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect" }) { Version = version };

    private CaseService On(string? version) => TestCases.Service(_cases, _clock, TestCases.Reading(_clock, Model(version)));

    private async Task<Dictionary<string, string>> FilesAsync(INewsModel? reader)
    {
        var documents = new LocalDocuments(new DocumentStore(_db), (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", DocumentSnapshots.TextHash(Text), "標題", Text)), _clock, reader);
        await documents.SubmitAsync([Url(1)], transient: false, Ct);
        await new JobDispatcher(_jobs, new BatchOptions(), _clock, documents.Fetcher).RunOnceAsync(Ct);
        var page = (await documents.GetAsync(Id(1), Ct))!;
        Assert.Equal(DocumentStatus.Read, page.Status);
        return new(ListSearchFiles.Case(Name)) { [DocumentSnapshots.FileName(Id(1))] = DocumentSnapshots.Write(page) };
    }

    private async Task<AnalysisRecord> NewCaseAsync(string? version, Dictionary<string, string> files, string key) =>
        await RevisionAsync((await On(version).CreateAsync("s-" + key, new TriggerEventId("e-" + key), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId, 1);

    private static string Json(object value) => JsonSerializer.Serialize(value, AmlJson.Options);

    private static (string?, ModelStanding?) ReadBy(AnalysisRecord revision) =>
        Assert.Single(revision.Lineage.Documents!) is var use ? (use.NewsModelVersion, use.NewsModelStanding) : default;

    [Theory]
    [InlineData("v1", ModelStanding.Current)]
    [InlineData("v2", ModelStanding.NotCurrent)]
    [InlineData(null, ModelStanding.NotCurrent)]
    public async Task A_kept_page_in_a_new_Case_keeps_its_candidate_and_decision_and_names_the_standing_of_its_version(string? inUse, ModelStanding standing)
    {
        var read = await FilesAsync(Model("v1"));
        var reused = await FilesAsync(Model(inUse));
        var before = await NewCaseAsync("v1", read, "before");

        var after = await NewCaseAsync(inUse, reused, "after");

        Assert.Equal(PersonReadBy.ModelRead, Assert.Single(Assert.Single(after.Result.Documents!).Persons, person => person.Candidate).ReadBy);
        Assert.Equal(Json(before.Result), Json(after.Result));
        Assert.Equal(("v1", standing), ReadBy(after));
    }

    [Fact]
    public async Task A_page_first_read_with_the_models_disabled_has_no_person_of_theirs_and_no_version()
    {
        var revision = await NewCaseAsync(null, await FilesAsync(null), "disabled");

        Assert.Equal([("李小明", PersonReadBy.RuleRead)], Assert.Single(revision.Result.Documents!).Persons.Select(person => (person.Name, person.ReadBy)));
        Assert.Empty(revision.Result.Alerts);
        Assert.Equal((null, null), ReadBy(revision));
    }

    [Fact]
    public async Task A_re_analysis_reads_the_standing_anew_and_leaves_the_earlier_revisions_as_they_were()
    {
        var files = await FilesAsync(Model("v1"));
        var first = await NewCaseAsync("v1", files, "again");

        foreach (var version in new[] { null, "v1" }) await On(version).ReanalyzeAsync(first.CaseId, TxtCaseReader.ReadFiles(files), Ct, files);

        var (disabled, enabled) = (await RevisionAsync(first.CaseId, 2), await RevisionAsync(first.CaseId, 3));
        Assert.Equal([ModelStanding.Current, ModelStanding.NotCurrent, ModelStanding.Current], new[] { first, disabled, enabled }.Select(revision => ReadBy(revision).Item2!.Value));
        Assert.Equal([Json(first.Result), Json(first.Result)], new[] { disabled, enabled }.Select(revision => Json(revision.Result)));
        Assert.Equal(Json(first), Json(await RevisionAsync(first.CaseId, 1)));
    }
}
