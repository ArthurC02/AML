using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(TxtCaseReader), typeof(CaseAnalyzer), typeof(ExplanationBuilder))]
public class JudgmentCaseTests
{
    private const string Name = "司徒明德";
    private const string Key = "JY:TPDM,115,金訴,1,20260615,1-1";

    private static DocumentRecord Judgment()
    {
        var read = DocumentLookups.Judgment($"被告{Name}犯詐欺取財罪，處有期徒刑一年。");
        return read with { ContentHash = DocumentSnapshots.TextHash(read.Text!), Persons = [.. read.Persons!.Select((p, i) => p with { ProfileKey = ProfileKey.DocumentPerson(read.DocumentId, i + 1, read.JudgmentId) })] };
    }

    private static CaseInput Input(DocumentRecord judgment, JudgmentLookup? lookup = null)
    {
        var files = ListSearchFiles.Case(Name);
        files[DocumentSnapshots.JudgmentFileName(judgment.DocumentId)] = DocumentSnapshots.Write(judgment);
        if (lookup is not null) files[CaseFiles.JudgmentLookup.FileName] = CaseFiles.JudgmentLookup.Write(lookup);
        return TxtCaseReader.ReadFiles(files);
    }

    [Fact]
    public void A_judgment_s_person_is_a_candidate_keyed_by_the_court_s_id()
    {
        var judgment = Judgment();

        var analysis = CaseAnalyzer.Analyze(Input(judgment), TestDates.AsOf);

        var person = Assert.Single(Assert.Single(analysis.Documents!).Persons);
        Assert.Equal((Name, true, RetrievalMode.SourceJudgment), (person.Name, person.Candidate, person.Mode));
        Assert.Equal(Key, Assert.Single(analysis.Alerts).Profile.ProfileKey.ToString());
        Assert.Equal($"裁判書_{judgment.DocumentId}.json", DocumentSnapshots.JudgmentFileName(judgment.DocumentId));
    }

    [Fact]
    public void A_judgment_is_decided_as_the_same_text_on_a_web_page_and_never_worded_a_web_page()
    {
        var judgment = Judgment();
        var web = DocumentLookups.Of(judgment.Text!) with { ContentHash = judgment.ContentHash };
        var files = ListSearchFiles.Case(Name);
        files[DocumentSnapshots.FoundFileName(web.DocumentId)] = DocumentSnapshots.Write(web);

        var (court, document) = (Input(judgment), TxtCaseReader.ReadFiles(files));
        var (ofCourt, ofDocument) = (CaseAnalyzer.Analyze(court, TestDates.AsOf), CaseAnalyzer.Analyze(document, TestDates.AsOf));

        Assert.Equal((ofDocument.Alerts[0].Identity.Decision, ofDocument.Alerts[0].PairResult), (ofCourt.Alerts[0].Identity.Decision, ofCourt.Alerts[0].PairResult));
        var told = ExplanationBuilder.Build(court, ofCourt).Alerts[0].Summary.ToString()!;
        Assert.Contains($"法院裁判書的人物 {Key}", told, StringComparison.Ordinal);
        Assert.DoesNotContain("網頁", told, StringComparison.Ordinal);
        Assert.Contains("收到網頁的人物 WEB:", ExplanationBuilder.Build(document, ofDocument).Alerts[0].Summary.ToString()!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_explanation_says_what_the_lookup_did_not_check()
    {
        var lookup = JudgmentLookup.Of(new("l-1"), null, [LookupIncompleteness.IndexRowUnreadable]);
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
        files[CaseFiles.JudgmentLookup.FileName] = "{";

        Assert.Equal(CaseFiles.JudgmentLookup.FileName, Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(files)).File);
    }
}
