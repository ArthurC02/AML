using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.Cases.Intake;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseInputGathering))]
public sealed class CaseInputGatheringTests : ServiceTestBase
{
    private const string Unknown = "0000000000000000000000000000000000000000000000000000000000000000";

    [Fact]
    public async Task An_upload_naming_an_unknown_document_is_refused()
    {
        var documents = new LocalDocuments(new DocumentStore(_db), (url, _) => throw new InvalidOperationException("nothing is fetched"), new ManualTimeProvider(T0));
        var gathering = new CaseInputGathering(documents, _listService, new TxtCaseReader());
        var upload = new CaseUpload(new Dictionary<string, SentFile>(), [Unknown], SearchList: false, PageUrls.None);

        var (gathered, refused) = await gathering.GatherAsync(upload, TestContext.Current.CancellationToken);

        Assert.Null(gathered);
        Assert.Equal([new UnusableDocument(Unknown, "NOT_FOUND", null)], refused!.Unusable);
        Assert.Empty(refused.NotReady);
    }

    [Fact]
    public async Task A_search_result_sent_with_a_batch_item_is_replaced_by_the_search_it_asks_for()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.Empty((await _listService.ImportAsync(new Dictionary<string, string> { [ListSearchFiles.FileName("701")] = ListSearchFiles.Profile("701", ["張文華"], []) }, ct)).Rejected);
        var files = ListSearchFiles.Case("張文華");
        files[ListSearchFile.FileName] = ListSearchSnapshot.Write(new(99, []));
        var gathering = new CaseInputGathering(new ScriptedDocuments(), _listService, new TxtCaseReader());

        var searched = await gathering.SearchedAsync(new("s-1", "e-1", files, SearchList: true), ct);

        Assert.Equal(["DJ:701"], TxtCaseReader.ReadFiles(searched.Files).Retrieved!.Candidates.Select(r => r.ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_file_sent_under_a_pinned_pages_name_is_replaced_by_the_page()
    {
        var page = new DocumentRecord(DocumentId.Parse(Unknown), "https://news.example.test/1", DocumentStatus.Read, T0, null, null, Text: "x", Persons: []);
        var name = DocumentSnapshots.FileName(page.DocumentId);
        var files = ListSearchFiles.Case("張文華").Append(new(name, "sent")).ToDictionary(f => f.Key, f => SentFile.Of(f.Value));
        var gathering = new CaseInputGathering(new ScriptedDocuments { Documents = { [page.DocumentId] = page } }, _listService, new TxtCaseReader());
        var upload = new CaseUpload(files, [Unknown], SearchList: false, PageUrls.None);

        var (gathered, _) = await gathering.GatherAsync(upload, TestContext.Current.CancellationToken);

        Assert.Equal(DocumentSnapshots.Write(page), gathered!.ToStore().Files[name]);
    }
}
