using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseInputGathering))]
public sealed class CaseInputGatheringTests : CaseDocumentsTestBase
{
    private static CaseUpload Upload(IReadOnlyDictionary<string, string> files, params string[] urls) =>
        new(files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetBytes(f.Value)), PageUrls: urls);

    private Task<GatheredInput> GatherAsync(CaseUpload upload) => Gathering(_service).GatherAsync(new(new("c-1"), upload), Ct);

    [Fact]
    public async Task A_search_result_sent_with_the_files_is_replaced_by_the_search_it_asks_for()
    {
        await ImportAsync(("701", ListSearchFiles.Profile("701", ["張文華"], [])));
        var files = ListSearchFiles.Case("張文華");
        files[Contracts.Cases.CaseFiles.ListSearch.FileName] = Contracts.Cases.CaseFiles.ListSearch.Write(new(99, []));

        var searched = await GatherAsync(Upload(files) with { SearchList = true });

        Assert.Equal(["DJ:701"], TxtCaseReader.ReadFiles(searched.Files).Retrieved!.Candidates.Select(r => r.ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_file_sent_under_a_pinned_pages_name_is_replaced_by_the_page()
    {
        Serve(1);
        await _documents.SubmitAsync([Url(1)], Ct);
        await Worker().RunOnceAsync(Ct);
        var name = DocumentSnapshots.FileName(Id(1));
        var pinned = (await GatherAsync(Upload(ListSearchFiles.Case("張文華"), Url(1)))).Files[name];
        var sent = pinned.Replace("2026-", "2025-", StringComparison.Ordinal);
        Assert.NotEqual(pinned, sent);
        var files = ListSearchFiles.Case("張文華").Append(new(name, sent)).ToDictionary();

        Assert.Equal(pinned, (await GatherAsync(Upload(files, Url(1)))).Files[name]);
    }
}
