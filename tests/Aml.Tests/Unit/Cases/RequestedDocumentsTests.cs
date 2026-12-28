using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(RequestedDocuments))]
public class RequestedDocumentsTests
{
    private static readonly DocumentId A = DocumentId.Parse(new('a', 64)), B = DocumentId.Parse(new('b', 64)), C = DocumentId.Parse(new('c', 64)), D = DocumentId.Parse(new('d', 64));

    private static DocumentRecord Document(DocumentId id, DocumentStatus status) => new(id, "https://news.example.test/a", status, new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), null, null);

    [Theory]
    [InlineData(false, null, false, "PENDING", null)]
    [InlineData(false, null, true, "PENDING", "DOCUMENT_NOT_SETTLED")]
    [InlineData(true, "READ", false, "READ", "PINNED")]
    [InlineData(true, "READ", true, "READ", "PINNED")]
    [InlineData(true, "REFUSED", false, "REFUSED", "DOCUMENT_NOT_READ")]
    [InlineData(true, "FAILED", true, "FAILED", "DOCUMENT_NOT_READ")]
    [InlineData(true, null, false, null, "DOCUMENT_NOT_READ")]
    public void A_document_as_read_has_its_status_and_use(bool settled, string? stored, bool waitOver, string? status, string? use)
    {
        var document = stored is null ? null : Document(A, EnumCodes.ParseCode<DocumentStatus>(stored));

        var requested = settled ? RequestedDocuments.Settled(A, document) : RequestedDocuments.Unsettled(A, waitOver);

        Assert.Equal((A, status, use), (requested.DocumentId, requested.Status is { } s ? EnumCodes.Code(s) : null, requested.Use is { } u ? EnumCodes.Code(u) : null));
    }

    [Fact]
    public void Merging_keeps_the_order_replaces_each_document_settled_and_adds_a_new_one_at_the_end()
    {
        IReadOnlyList<RequestedDocument> current = [new(A, DocumentStatus.Read, DocumentOutcome.Pinned), new(B, DocumentStatus.Pending), new(C, DocumentStatus.Pending)];

        var merged = RequestedDocuments.Merge(current, [new(C, DocumentStatus.Read, DocumentOutcome.Pinned), new(B, DocumentStatus.Failed, DocumentOutcome.DocumentNotRead), new(D, null, DocumentOutcome.DocumentNotRead)]);

        Assert.Equal([new(A, DocumentStatus.Read, DocumentOutcome.Pinned), new(B, DocumentStatus.Failed, DocumentOutcome.DocumentNotRead), new(C, DocumentStatus.Read, DocumentOutcome.Pinned),
            new RequestedDocument(D, null, DocumentOutcome.DocumentNotRead)], merged);
        Assert.Equal([new(B, DocumentStatus.Pending)], RequestedDocuments.Merge(null, [new(B, DocumentStatus.Pending)]));
    }

    [Fact]
    public void Pending_documents_are_those_without_a_use()
    {
        IReadOnlyList<RequestedDocument> documents = [new(A, DocumentStatus.Read, DocumentOutcome.Pinned), new(B, DocumentStatus.Pending), new(C, DocumentStatus.Pending, DocumentOutcome.DocumentNotSettled)];

        Assert.Equal([B], RequestedDocuments.Pending(documents));
        Assert.Equal(new PageUrlCounts(1, 1, 1), PageUrlCounts.Of(documents));
    }

    [Fact]
    public void The_file_holds_each_document_by_its_id_status_and_use_and_reads_back_the_same()
    {
        IReadOnlyList<RequestedDocument> documents = [new(A, DocumentStatus.Read, DocumentOutcome.Pinned), new(B, DocumentStatus.Pending), new(C, null, DocumentOutcome.DocumentNotRead)];

        var json = CaseFiles.RequestedDocuments.Write(documents);

        Assert.Equal($$"""[{"documentId":"{{A}}","status":"READ","use":"PINNED"},{"documentId":"{{B}}","status":"PENDING"},{"documentId":"{{C}}","use":"DOCUMENT_NOT_READ"}]""", json);
        Assert.Equal(documents, CaseFiles.RequestedDocuments.Read(json));
        Assert.Equal(documents, CaseFiles.RequestedDocuments.In(new Dictionary<string, string> { ["案件資訊.txt"] = "", ["網頁網址.json"] = json }));
        Assert.Null(CaseFiles.RequestedDocuments.In(new Dictionary<string, string> { ["案件資訊.txt"] = "" }));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[{\"status\":\"READ\"}]")]
    [InlineData("[{\"documentId\":\"QZMARK7\",\"status\":\"READ\"}]")]
    public void A_file_that_is_no_list_of_documents_is_refused(string json) =>
        Assert.ThrowsAny<JsonException>(() => CaseFiles.RequestedDocuments.Read(json));

    [Fact]
    public void A_case_input_reads_the_file_into_its_result_and_its_input_hashes()
    {
        var files = ListSearchFiles.Case("張文華");
        IReadOnlyList<RequestedDocument> documents = [new(A, DocumentStatus.Pending), new(B, null, DocumentOutcome.DocumentNotRead)];
        files[CaseFiles.RequestedDocuments.FileName] = CaseFiles.RequestedDocuments.Write(documents);

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Equal(documents, input.RequestedDocuments);
        Assert.Contains(CaseFiles.RequestedDocuments.FileName, input.SourceHashes!.Keys);
        Assert.Equal(documents, CaseAnalyzer.Analyze(input, TestDates.AsOf).RequestedDocuments);
        Assert.Null(CaseAnalyzer.Analyze(TxtCaseReader.ReadFiles(ListSearchFiles.Case("張文華")), TestDates.AsOf).RequestedDocuments);
        files[CaseFiles.RequestedDocuments.FileName] = "[{}]";
        Assert.Equal(CaseFiles.RequestedDocuments.FileName, Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files)).File);
    }

    [Fact]
    public void Each_url_is_read_by_the_page_url_rules_naming_the_index_and_rule_of_each_broken_one()
    {
        var urls = PageUrls.Read(["https://News.Example.test/a?utm_source=x#top", "https://user:secret@news.example.test/b", null, "http://news.example.test:8080/c", "https://news.example.test/d"]);

        Assert.Equal(["https://news.example.test/a", "https://news.example.test/d"], urls.Canonical);
        Assert.Equal([new BrokenPageUrl(1, "a user name or password in the URL"), new BrokenPageUrl(2, "no URL"), new BrokenPageUrl(3, "a port other than 80 or 443")], urls.Broken);
        Assert.Equal((false, false), (urls.TooMany, urls.Taken));
    }

    [Theory]
    [InlineData(0, true, false, 0)]
    [InlineData(500, true, false, 500)]
    [InlineData(501, false, true, 0)]
    public void A_list_of_urls_is_taken_up_to_500(int count, bool taken, bool tooMany, int canonical)
    {
        var urls = PageUrls.Read([.. Enumerable.Range(0, count).Select(n => $"https://news.example.test/a/{n}")]);

        Assert.Equal((taken, tooMany, canonical, 0), (urls.Taken, urls.TooMany, urls.Canonical.Count, urls.Broken.Count));
    }

    [Fact]
    public void The_counts_of_a_case_input_are_none_without_urls()
    {
        Assert.Null(CaseDocumentsService.Counts(ListSearchFiles.Case("張文華")));
        Assert.Equal(new PageUrlCounts(0, 1, 0), CaseDocumentsService.Counts(new Dictionary<string, string> { [CaseFiles.RequestedDocuments.FileName] = CaseFiles.RequestedDocuments.Write([new(A, DocumentStatus.Pending)]) }));
    }

    [Fact]
    public void The_job_that_pins_a_cases_documents_has_one_key_a_case()
    {
        Assert.Equal(new IdempotencyKey("PIN_CASE_DOCUMENTS:case-1"), CaseDocumentsService.IdempotencyKey(new CaseId("case-1")));
    }

    [Theory]
    [InlineData(@"in\網頁網址.json")]
    [InlineData("in/網頁網址.json")]
    public void The_requested_documents_file_is_found_in_a_folder(string name) => Assert.True(CaseFiles.RequestedDocuments.IsFile(name));
}
