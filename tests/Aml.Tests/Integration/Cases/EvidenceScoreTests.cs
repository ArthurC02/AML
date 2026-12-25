using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Infra.Cases.Txt;
using Aml.Core.Cases.Scoring;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(EvidenceScore))]
public class EvidenceScoreTests
{
    private static (CaseAnalysis Analysis, CaseExplanation Explanation) Build(string gc)
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder(gc));
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        return (a, ExplanationBuilder.Build(input, a, asOf: TestDates.AsOf));
    }

    [Fact]
    public void A_golden_case_hit_carries_its_complete_account()
    {
        var (a, e) = Build("GC-03");
        var hit = Assert.Single(e.Hits);
        var score = hit.EvidenceScore;

        Assert.Equal(("score-proposal-0.4", "PROPOSED", 8m), (score.PolicyVersion, score.Approval, score.Identity.Total));
        Assert.Equal(a.Hits[0].Identity.Evidence.Count, score.Identity.Items.Count);
        Assert.Equal(("SCORE_DOB_YEAR", 8m), score.Identity.Items.Where(i => i.Code is not null).Select(i => (i.Code!, i.Points)).Single());
        Assert.Equal(score.Identity.Total, score.Identity.Items.Sum(i => i.Points));
        Assert.Equal(hit.SourceConditions.Select(c => c.Type), score.Conditions.Select(c => c.Type));
        Assert.Equal((IdentityDecision.ProbableMatch, a.Hits[0].Identity.ReasonCodes), (hit.IdentityDecision, hit.ReasonCodes));
    }

    [Fact]
    public void An_entity_record_hit_carries_the_entity_note_through_the_builder()
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-03"));
        var entity = input with { Profiles = input.Profiles.ToDictionary(p => p.Key, p => p.Value with { RecordType = "Entity" }) };

        Assert.Equal([], Applied(input));
        Assert.Equal(["SCORE_CAPPED_ENTITY_RECORD"], Applied(entity));

        static IReadOnlyList<string> Applied(CaseInput input) =>
            Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf), asOf: TestDates.AsOf).Hits).EvidenceScore.Identity.Applied;
    }

    [Fact]
    public void A_stored_explanation_without_the_block_is_refused()
    {
        var without = JsonSerializer.SerializeToNode(Build("GC-03").Explanation, AmlJson.Options)!;
        Assert.True(without["hits"]![0]!.AsObject().Remove("evidenceScore"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CaseExplanation>(without.ToJsonString(), AmlJson.Options));
    }
}
