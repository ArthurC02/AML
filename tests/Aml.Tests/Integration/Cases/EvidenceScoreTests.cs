using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Infra.Cases.Txt;
using Aml.Core.Cases.Scoring;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// The explanation carries each hit's evidence score (scoring-rule.md#explanation), built from the same identity result and
/// conditions the decision used; the decision and its reason codes stay the rules'.
/// </summary>
[Integration(typeof(EvidenceScore))]
public class EvidenceScoreTests
{
    private static (CaseAnalysis Analysis, CaseExplanation Explanation) Build(string gc)
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder(gc));
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        return (a, ExplanationBuilder.Build(input, a, asOf: TestDates.AsOf));
    }

    // GC-03 (scoring-rule.md#identity-score): name, gender and nationality EXACT (0), the birth year agrees (+8), the
    // cross-country address 0; every group of the pair a row; the rules' PROBABLE_MATCH unchanged.
    [Fact]
    public void A_golden_case_hit_carries_its_complete_account()
    {
        var (a, e) = Build("GC-03");
        var hit = Assert.Single(e.Hits);
        var score = hit.EvidenceScore!;

        Assert.Equal(("score-proposal-0.4", "PROPOSED", 8m), (score.PolicyVersion, score.Approval, score.Identity.Total));
        Assert.Equal(a.Hits[0].Identity.Evidence.Count, score.Identity.Items.Count);
        Assert.Equal(("SCORE_DOB_YEAR", 8m), score.Identity.Items.Where(i => i.Code is not null).Select(i => (i.Code!, i.Points)).Single());
        Assert.Equal(score.Identity.Total, score.Identity.Items.Sum(i => i.Points));
        Assert.Equal(hit.SourceConditions.Select(c => c.Type), score.Conditions.Select(c => c.Type));
        Assert.Equal((IdentityDecision.ProbableMatch, a.Hits[0].Identity.ReasonCodes), (hit.IdentityDecision, hit.ReasonCodes));
    }

    // GC-01: the impossible age is the veto; the block lists it and decides nothing beyond the rules' NO_MATCH.
    [Fact]
    public void A_vetoed_golden_case_lists_the_veto()
    {
        var (_, e) = Build("GC-01");
        Assert.All(e.Hits, h => Assert.Equal(["IMPOSSIBLE_AGE_AT_REPORTED_EVENT"], h.EvidenceScore!.Identity.Applied));
        Assert.All(e.Hits, h => Assert.Equal(IdentityDecision.NoMatch, h.IdentityDecision));
    }

    // Through the builder: a Profile that is not a Person record carries the entity note; the same Case as a Person does not.
    [Fact]
    public void An_entity_record_hit_carries_the_entity_note_through_the_builder()
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-03"));
        var entity = input with { Profiles = input.Profiles.ToDictionary(p => p.Key, p => p.Value with { RecordType = "Entity" }) };

        Assert.Equal([], Applied(input));
        Assert.Equal(["SCORE_CAPPED_ENTITY_RECORD"], Applied(entity));

        static IReadOnlyList<string> Applied(CaseInput input) =>
            Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf), asOf: TestDates.AsOf).Hits).EvidenceScore!.Identity.Applied;
    }

    [Fact]
    public void The_block_round_trips_and_a_stored_explanation_without_it_still_reads()
    {
        var (_, e) = Build("GC-03");
        var json = JsonSerializer.Serialize(e, AmlJson.Options);
        Assert.Contains("\"evidenceScore\":{", json, StringComparison.Ordinal);
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<CaseExplanation>(json, AmlJson.Options), AmlJson.Options));

        var old = JsonNode.Parse(json)!;
        foreach (var h in old["hits"]!.AsArray()) h!.AsObject().Remove("evidenceScore");
        var read = JsonSerializer.Deserialize<CaseExplanation>(old.ToJsonString(), AmlJson.Options)!;
        Assert.Null(Assert.Single(read.Hits).EvidenceScore);
        Assert.Equal(e.Hits[0].Summary, read.Hits[0].Summary);
    }
}
