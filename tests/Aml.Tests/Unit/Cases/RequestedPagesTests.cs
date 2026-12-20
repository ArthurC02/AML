using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// A Case's URLs (pageUrls, external-sources.md#received-url-source-2): each page's status and use, the file the Case's
/// input keeps them in, and the URL rules.
/// </summary>
[Unit(typeof(RequestedPages))]
public class RequestedPagesTests
{
    private static readonly PageId A = PageId.Parse(new('a', 64)), B = PageId.Parse(new('b', 64)), C = PageId.Parse(new('c', 64)), D = PageId.Parse(new('d', 64));

    private static PageRecord Page(PageId id, PageStatus status) => new(id, "https://news.example.test/a", status, new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), null, null);

    // A page as read × whether the wait is over: PENDING has no use while it may be waited for and is PAGE_NOT_SETTLED once it
    // may not; READ is PINNED; REFUSED, FAILED and no page are PAGE_NOT_READ, whatever the wait.
    [Theory]
    [InlineData(false, null, false, "PENDING", null)]
    [InlineData(false, null, true, "PENDING", "PAGE_NOT_SETTLED")]
    [InlineData(true, "READ", false, "READ", "PINNED")]
    [InlineData(true, "READ", true, "READ", "PINNED")]
    [InlineData(true, "REFUSED", false, "REFUSED", "PAGE_NOT_READ")]
    [InlineData(true, "FAILED", true, "FAILED", "PAGE_NOT_READ")]
    [InlineData(true, null, false, null, "PAGE_NOT_READ")]
    public void A_page_as_read_has_its_status_and_use(bool settled, string? stored, bool waitOver, string? status, string? use)
    {
        var page = stored is null ? null : Page(A, EnumCodes.ParseCode<PageStatus>(stored));

        var requested = RequestedPages.Of(A, settled, page, waitOver);

        Assert.Equal((A, status, use), (requested.PageId, requested.Status is { } s ? EnumCodes.Code(s) : null, requested.Use is { } u ? EnumCodes.Code(u) : null));
    }

    [Fact]
    public void Merging_keeps_the_order_replaces_each_page_settled_and_adds_a_new_one_at_the_end()
    {
        IReadOnlyList<RequestedPage> current = [new(A, PageStatus.Read, PageOutcome.Pinned), new(B, PageStatus.Pending), new(C, PageStatus.Pending)];

        var merged = RequestedPages.Merge(current, [new(C, PageStatus.Read, PageOutcome.Pinned), new(B, PageStatus.Failed, PageOutcome.PageNotRead), new(D, null, PageOutcome.PageNotRead)]);

        Assert.Equal([new(A, PageStatus.Read, PageOutcome.Pinned), new(B, PageStatus.Failed, PageOutcome.PageNotRead), new(C, PageStatus.Read, PageOutcome.Pinned),
            new RequestedPage(D, null, PageOutcome.PageNotRead)], merged);
        Assert.Equal([new(B, PageStatus.Pending)], RequestedPages.Merge(null, [new(B, PageStatus.Pending)]));
    }

    [Fact]
    public void Pending_pages_are_those_without_a_use()
    {
        IReadOnlyList<RequestedPage> pages = [new(A, PageStatus.Read, PageOutcome.Pinned), new(B, PageStatus.Pending), new(C, PageStatus.Pending, PageOutcome.PageNotSettled)];

        Assert.Equal([B], RequestedPages.Pending(pages));
        Assert.Equal(new PageUrlCounts(1, 1, 1), PageUrlCounts.Of(pages));
    }

    // The file as stored: codes, an absent status or use left out, read back the same.
    [Fact]
    public void The_file_holds_each_page_by_its_id_status_and_use_and_reads_back_the_same()
    {
        IReadOnlyList<RequestedPage> pages = [new(A, PageStatus.Read, PageOutcome.Pinned), new(B, PageStatus.Pending), new(C, null, PageOutcome.PageNotRead)];

        var json = RequestedPages.Write(pages);

        Assert.Equal($$"""[{"pageId":"{{A}}","status":"READ","use":"PINNED"},{"pageId":"{{B}}","status":"PENDING"},{"pageId":"{{C}}","use":"PAGE_NOT_READ"}]""", json);
        Assert.Equal(pages, RequestedPages.Read(json));
        Assert.Equal(pages, RequestedPages.In(new Dictionary<string, string> { ["案件資訊.txt"] = "", [RequestedPages.FileName] = json }));
        Assert.Empty(RequestedPages.In(new Dictionary<string, string> { ["案件資訊.txt"] = "" }));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[{}]")]
    [InlineData("[{\"status\":\"READ\"}]")]
    [InlineData("[{\"pageId\":\"QZMARK7\",\"status\":\"READ\"}]")]
    public void A_file_that_is_no_list_of_pages_is_refused(string json) =>
        Assert.ThrowsAny<JsonException>(() => RequestedPages.Read(json));

    // The Case's input keeps the file beside the export files: read into the input, hashed as an input file, and copied into
    // the revision's result as it stands; a file that cannot be read is INPUT_UNREADABLE.
    [Fact]
    public void A_case_input_reads_the_file_into_its_result_and_its_input_hashes()
    {
        var files = ListSearchFiles.Case("張文華");
        IReadOnlyList<RequestedPage> pages = [new(A, PageStatus.Pending), new(B, null, PageOutcome.PageNotRead)];
        files[RequestedPages.FileName] = RequestedPages.Write(pages);

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Equal(pages, input.RequestedPages);
        Assert.Contains(RequestedPages.FileName, input.SourceHashes!.Keys);
        Assert.Equal(pages, CaseAnalyzer.Analyze(input, TestDates.AsOf).RequestedPages);
        Assert.Null(CaseAnalyzer.Analyze(TxtCaseReader.ReadFiles(ListSearchFiles.Case("張文華")), TestDates.AsOf).RequestedPages);
        files[RequestedPages.FileName] = "[{}]";
        Assert.Equal(RequestedPages.FileName, Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files)).File);
    }

    // Each URL by the page-URL rules, in order: the canonical forms of those that can be fetched, and each other by its index
    // and the rule it breaks; the list is not taken.
    [Fact]
    public void Each_url_is_read_by_the_page_url_rules_naming_the_index_and_rule_of_each_broken_one()
    {
        var urls = PageUrls.Read(["https://News.Example.test/a?utm_source=x#top", "https://user:secret@news.example.test/b", null, "http://news.example.test:8080/c", "https://news.example.test/d"]);

        Assert.Equal(["https://news.example.test/a", "https://news.example.test/d"], urls.Canonical);
        Assert.Equal([new BrokenPageUrl(1, "a user name or password in the URL"), new BrokenPageUrl(2, "no URL"), new BrokenPageUrl(3, "a port other than 80 or 443")], urls.Broken);
        Assert.Equal((false, false), (urls.TooMany, urls.Taken));
    }

    // At most 500 URLs (the most one waited read takes): 500 are taken, 501 are too many and read no URL; none given is taken
    // and empty.
    [Theory]
    [InlineData(0, true, false, 0)]
    [InlineData(1, true, false, 1)]
    [InlineData(500, true, false, 500)]
    [InlineData(501, false, true, 0)]
    public void A_list_of_urls_is_taken_up_to_500(int count, bool taken, bool tooMany, int canonical)
    {
        var urls = PageUrls.Read([.. Enumerable.Range(0, count).Select(n => $"https://news.example.test/a/{n}")]);

        Assert.Equal((taken, tooMany, canonical, 0), (urls.Taken, urls.TooMany, urls.Canonical.Count, urls.Broken.Count));
        Assert.Equal(500, PageUrls.Max);
    }

    [Fact]
    public void The_counts_of_a_case_input_are_none_without_urls()
    {
        Assert.Null(CasePagesService.Counts(ListSearchFiles.Case("張文華")));
        Assert.Equal(new PageUrlCounts(0, 1, 0), CasePagesService.Counts(new Dictionary<string, string> { [RequestedPages.FileName] = RequestedPages.Write([new(A, PageStatus.Pending)]) }));
        Assert.Equal(new IdempotencyKey("PIN_CASE_PAGES:case-1"), CasePagesService.IdempotencyKey(new CaseId("case-1")));
    }

    // Each reader of a Case file name reads a name in a folder as it did with Path.GetFileName on Windows.
    [Theory]
    [InlineData(@"in\網頁網址.json")]
    [InlineData("in/網頁網址.json")]
    public void The_requested_pages_file_is_found_in_a_folder(string name) => Assert.True(RequestedPages.IsFile(name));
}
