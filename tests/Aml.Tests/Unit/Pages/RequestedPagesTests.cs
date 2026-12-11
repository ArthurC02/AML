using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;

namespace Aml.Tests.Unit.Pages;

/// <summary>A Case's URLs (pageUrls, external-sources.md#received-url-source-2): each page's status and use, the file the
/// Case's input keeps them in, the URL rules and the job's settings.</summary>
public class RequestedPagesTests
{
    private static readonly string A = new('a', 64), B = new('b', 64), C = new('c', 64);

    private static PageRecord Page(string id, PageStatus status) => new(id, "https://news.example.test/a", status, new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), null, null);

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

        var merged = RequestedPages.Merge(current, [new(C, PageStatus.Read, PageOutcome.Pinned), new(B, PageStatus.Failed, PageOutcome.PageNotRead), new("d", null, PageOutcome.PageNotRead)]);

        Assert.Equal([new(A, PageStatus.Read, PageOutcome.Pinned), new(B, PageStatus.Failed, PageOutcome.PageNotRead), new(C, PageStatus.Read, PageOutcome.Pinned),
            new RequestedPage("d", null, PageOutcome.PageNotRead)], merged);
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
        Assert.Equal("PIN_CASE_PAGES:case-1", CasePagesService.IdempotencyKey("case-1"));
    }

    // The job's two waits obey every page-waiting job's bounds (Batch:Timeout 2 min here, 20 min where 300 s is tried): the
    // overall wait above zero; the per-attempt wait whole seconds from 0 to half of Batch:Timeout and at most 300.
    [Theory]
    [InlineData(60, 30, 2, null)]
    [InlineData(60, 0, 2, null)]
    [InlineData(60, 60, 2, null)]
    [InlineData(60, 300, 20, null)]
    [InlineData(0, 30, 2, "CasePages:MaxWaitMinutes must be above zero.")]
    [InlineData(60, -1, 2, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 61, 2, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 301, 20, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    [InlineData(60, 1.5, 2, "CasePages:PageWaitSeconds must be whole seconds, not negative, and at most half of Batch:Timeout and at most 300.")]
    public void The_jobs_waits_obey_the_bounds_of_every_page_waiting_job(double waitMinutes, double pageWaitSeconds, double batchMinutes, string? refused)
    {
        var options = new CasePagesOptions { MaxWait = TimeSpan.FromMinutes(waitMinutes), PageWait = TimeSpan.FromSeconds(pageWaitSeconds) };

        var e = Record.Exception(() => options.Validate(TimeSpan.FromMinutes(batchMinutes)));

        Assert.Equal(refused, (e as InvalidOperationException)?.Message);
        Assert.Equal((TimeSpan.FromMinutes(60), TimeSpan.FromSeconds(30)), (new CasePagesOptions().MaxWait, new CasePagesOptions().PageWait));
    }
}
