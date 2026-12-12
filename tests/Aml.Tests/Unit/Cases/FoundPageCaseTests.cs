using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Unit.Cases;

/// <summary>How a page the grounding search found enters a Case's input (external-sources.md#grounding-search-source-3). Invented names.</summary>
[Unit(typeof(TxtCaseReader), typeof(CaseAnalyzer))]
public class FoundPageCaseTests
{
    // One page in a Case's input both as a received page and as a found page, whichever came first: one page, read as
    // received (SOURCE_PAGE), its persons screened once. Keys in a folder, split by / or \, read the same on every operating
    // system (ProfileFileNames.LastSegment).
    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "")]
    [InlineData(true, @"in\")]
    [InlineData(false, @"in\")]
    [InlineData(true, "in/")]
    public void A_page_both_received_and_found_is_one_received_page(bool foundFirst, string folder)
    {
        const string name = "司徒明德";
        var page = Page($"被告{name}涉嫌詐欺，遭臺北地檢署提起公訴。");
        var snapshot = PageSnapshots.Write(page);
        var input = ListSearchFiles.Case(name).ToDictionary(f => folder + f.Key, f => f.Value);
        if (foundFirst) input[folder + PageSnapshots.FoundFileName(page.PageId)] = snapshot;
        input[folder + PageSnapshots.FileName(page.PageId)] = snapshot;
        if (!foundFirst) input[folder + PageSnapshots.FoundFileName(page.PageId)] = snapshot;

        var read = TxtCaseReader.ReadFiles(input);
        var screened = Assert.Single(CaseAnalyzer.Analyze(read, TestDates.AsOf).Pages!);

        Assert.Equal((1, (IReadOnlyList<PageId>?)null), (read.Pages!.Count, read.FoundPageIds));
        Assert.Equal([(name, RetrievalMode.SourcePage)], screened.Persons.Select(p => (p.Name, p.Mode)));
        Assert.DoesNotContain(PageSnapshots.FoundFileName(page.PageId), read.SourceHashes!.Keys);
        Assert.Contains(PageSnapshots.FileName(page.PageId), read.SourceHashes.Keys);
        Assert.DoesNotContain(read.SourceHashes.Keys, k => k.Contains('/', StringComparison.Ordinal) || k.Contains('\\', StringComparison.Ordinal));
    }

    // A legal-person subject through a found page: the firm its judgment names is a candidate as on a received page. A firm
    // row has no retrieval mode of its own; the page's mode is on its persons' rows (none here).
    [Fact]
    public void A_firm_named_on_a_found_page_is_a_candidate_of_a_legal_person()
    {
        const string firm = "大明實業股份有限公司";
        var page = Page($"金管會今日裁罰{firm}新臺幣三百萬元。") with
        {
            Persons = [],
            Judgment = new PageJudgment(PageJudgmentStatus.Judged, PageCategory.Regulatory, false, PageTier.Key, [new PageParty(firm, PagePartyKind.Firm)], "v"),
        };
        var input = new Dictionary<string, string>(ListSearchFiles.Case(firm, taxId: "12345675")) { [PageSnapshots.FoundFileName(page.PageId)] = PageSnapshots.Write(page) };

        var read = TxtCaseReader.ReadFiles(input);
        var analysis = CaseAnalyzer.Analyze(read, TestDates.AsOf);

        Assert.Equal([page.PageId], read.FoundPageIds);
        Assert.True(Assert.Single(Assert.Single(analysis.Pages!).Firms!).Candidate);
        Assert.Contains(analysis.Hits, h => h.Profile.ProfileKey.ToString() == $"WEB:{page.PageId}-F1");
    }

    private static PageRecord Page(string text)
    {
        const string url = "https://news.example.com/a";
        var id = PageId.Of(url);
        var reading = PageReadings.Read(id, text, null, []);
        return new PageRecord(id, url, PageStatus.Read, DateTimeOffset.UnixEpoch, FinalUrl: url, MediaType: "text/html",
            FetchedAt: DateTimeOffset.UnixEpoch, ContentHash: PageSnapshots.TextHash(text), Text: text, Persons: reading.Persons, OtherEvents: reading.OtherEvents);
    }
}
