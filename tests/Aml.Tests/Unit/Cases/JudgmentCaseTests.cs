using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.Cases;

/// <summary>A court judgment in a Case's input (external-sources.md#the-judgment-lookup-of-a-case): its persons compared as a
/// web page's are, and named a judgment wherever a person reads of it. Invented names.</summary>
[Unit(typeof(TxtCaseReader), typeof(CaseAnalyzer), typeof(ExplanationBuilder))]
public class JudgmentCaseTests
{
    private const string Name = "司徒明德";
    private const string Key = "JY:TPDM,115,金訴,1,20260615,1-1";

    private static PageRecord Judgment()
    {
        var read = LookupPages.Judgment($"被告{Name}犯詐欺取財罪，處有期徒刑一年。");
        return read with { ContentHash = PageSnapshots.TextHash(read.Text!), Persons = [.. read.Persons!.Select((p, i) => p with { ProfileKey = ProfileKey.PagePerson(read.PageId, i + 1, read.JudgmentId) })] };
    }

    private static CaseInput Input(PageRecord judgment, JudgmentLookup? lookup = null)
    {
        var files = ListSearchFiles.Case(Name);
        files[PageSnapshots.JudgmentFileName(judgment.PageId)] = PageSnapshots.Write(judgment);
        if (lookup is not null) files[JudgmentLookupFile.FileName] = JudgmentLookupFile.Write(lookup);
        return TxtCaseReader.ReadFiles(files);
    }

    [Fact]
    public void A_judgment_s_person_is_a_candidate_keyed_by_the_court_s_id()
    {
        var judgment = Judgment();

        var analysis = CaseAnalyzer.Analyze(Input(judgment), TestDates.AsOf);

        var person = Assert.Single(Assert.Single(analysis.Pages!).Persons);
        Assert.Equal((Name, true, RetrievalMode.SourceJudgment), (person.Name, person.Candidate, person.Mode));
        Assert.Equal(Key, Assert.Single(analysis.Hits).Profile.ProfileKey.ToString());
        Assert.Equal($"裁判書_{judgment.PageId}.json", PageSnapshots.JudgmentFileName(judgment.PageId));
    }

    // The same pair from the same text: only where it came from is worded otherwise.
    [Fact]
    public void A_judgment_is_decided_as_the_same_text_on_a_web_page_and_never_worded_a_web_page()
    {
        var judgment = Judgment();
        var web = LookupPages.Of(judgment.Text!) with { ContentHash = judgment.ContentHash };
        var files = ListSearchFiles.Case(Name);
        files[PageSnapshots.FoundFileName(web.PageId)] = PageSnapshots.Write(web);

        var (court, page) = (Input(judgment), TxtCaseReader.ReadFiles(files));
        var (ofCourt, ofPage) = (CaseAnalyzer.Analyze(court, TestDates.AsOf), CaseAnalyzer.Analyze(page, TestDates.AsOf));

        Assert.Equal((ofPage.Hits[0].Identity.Decision, ofPage.Hits[0].PairResult), (ofCourt.Hits[0].Identity.Decision, ofCourt.Hits[0].PairResult));
        var told = ExplanationBuilder.Build(court, ofCourt).Hits[0].Summary.ToString()!;
        Assert.Contains($"法院裁判書的人物 {Key}", told, StringComparison.Ordinal);
        Assert.DoesNotContain("網頁", told, StringComparison.Ordinal);
        Assert.Contains("收到網頁的人物 WEB:", ExplanationBuilder.Build(page, ofPage).Hits[0].Summary.ToString()!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_explanation_says_what_the_lookup_did_not_check()
    {
        var lookup = JudgmentLookup.Of(new("l-1"), null, [LookupIncompleteness.IndexRowUnreadable], null, 0, []);
        var input = Input(Judgment(), lookup);

        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);

        Assert.True(lookup.StillHoldsAfter(analysis.JudgmentLookup!));
        Assert.Equal("裁判書查詢不完整，不得視為查無裁判書（索引有無法讀取的資料）", ExplanationBuilder.Build(input, analysis).JudgmentLookup);
        Assert.Null(ExplanationBuilder.Build(Input(Judgment()), CaseAnalyzer.Analyze(Input(Judgment()), TestDates.AsOf)).JudgmentLookup);
    }

    [Fact]
    public void A_broken_lookup_file_is_a_malformed_input_and_not_an_absent_lookup()
    {
        var files = ListSearchFiles.Case(Name);
        files[JudgmentLookupFile.FileName] = "{";

        Assert.Equal(JudgmentLookupFile.FileName, Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files)).File);
    }
}
