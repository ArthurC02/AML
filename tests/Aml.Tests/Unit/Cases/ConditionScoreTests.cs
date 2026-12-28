using System.Text.Json;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Tests.Unit.Cases.ScoredPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ScoringRule))]
public class ConditionScoreTests
{
    [Theory]
    [InlineData(ConditionStatus.Hit, ConditionBasis.Flag, "100", "SCORE_CONDITION_BASIS")]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.Unmapped, "40", "UNMAPPED_CATEGORY")]
    [InlineData(ConditionStatus.Unknown, ConditionBasis.Flag, "40", "SOURCE_CONDITION_UNKNOWN")]
    [InlineData(ConditionStatus.NotHit, ConditionBasis.Flag, "0", "SCORE_CONDITION_BASIS")]
    public void A_list_condition_scores_its_basis(ConditionStatus status, ConditionBasis basis, string points, string code)
    {
        var s = ScoringRule.Condition(new SourceCondition(ListType.Pep, status, basis, [], LegalStage.Unknown, null, []));
        var item = Assert.Single(s.Items);
        Assert.Equal((ListType.Pep, D(points), code, "PEP", SourceKind.OfficialList), (s.Type, s.Total, item.Code, item.Of, item.Source));
    }

    private static SourceCondition DocumentPerson(ConditionStatus status, LegalStage stage, params string[] codes) =>
        new(ListType.AdverseMedia, status, ConditionBasis.DocumentReading, [], stage, null, codes);

    [Theory]
    [InlineData(LegalStage.Convicted, "CONVICTED", "60")]
    [InlineData(LegalStage.Wanted, "WANTED", "54")]
    [InlineData(LegalStage.Indicted, "INDICTED", "48")]
    [InlineData(LegalStage.Alleged, "ALLEGED", "30")]
    [InlineData(LegalStage.Acquitted, "ACQUITTED", "6")]
    [InlineData(LegalStage.Dismissed, "DISMISSED", "6")]
    public void A_document_person_scores_its_stage_at_the_news_factor(LegalStage stage, string of, string points)
    {
        var s = ScoringRule.Condition(DocumentPerson(ConditionStatus.Hit, stage));
        var item = Assert.Single(s.Items);
        Assert.Equal((ListType.AdverseMedia, D(points), of, "SCORE_CONDITION_STAGE", SourceKind.AllowlistedNews), (s.Type, s.Total, item.Of, item.Code, item.Source));
        Assert.Empty(s.Applied);
    }

    [Fact]
    public void An_unknown_stage_is_listed_and_scores_nothing()
    {
        var s = ScoringRule.Condition(DocumentPerson(ConditionStatus.Unknown, LegalStage.Unknown));
        Assert.Equal((0m, 0), (s.Total, s.Items.Count));
        Assert.Equal(["SCORE_CONDITION_STAGE_UNKNOWN"], s.Applied);
    }

    [Theory]
    [InlineData(LegalStage.Indicted, "INDICTED")]
    [InlineData(LegalStage.Unknown, "ADVERSE_MEDIA")]
    public void A_document_person_who_is_no_suspect_scores_zero_whatever_the_stage(LegalStage stage, string of)
    {
        var s = ScoringRule.Condition(DocumentPerson(ConditionStatus.NotHit, stage, SourceConditions.DocumentPersonNotSuspect));
        var item = Assert.Single(s.Items);
        Assert.Equal((0m, of, "SCORE_CONDITION_STAGE", 0m), (s.Total, item.Of, item.Code, item.Points));
        Assert.Empty(s.Applied);
    }

    [Fact]
    public void A_document_record_counts_at_the_news_factor()
    {
        Assert.Equal(8m, ScoringRule.Identity(Pair(["DobYear"]), entityRecord: false, ScoringRule.RecordSource(ProfileKey.Of("DJ:1"))).Total);
        Assert.Equal(4.8m, ScoringRule.Identity(Pair(["DobYear"]), entityRecord: false, ScoringRule.RecordSource(ProfileKey.Of($"WEB:{new string('a', 64)}-1"))).Total);
    }

    private const string RulesDecide = "身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。";

    [Theory]
    [InlineData(IdentityDecision.Review)]
    [InlineData(IdentityDecision.Match)]
    [InlineData(IdentityDecision.NoMatch)]
    public void The_account_carries_no_decision_wording(IdentityDecision decision)
    {
        IdentityResult Conclude(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
            decision == IdentityDecision.Review ? IdentityResult.HeldForSourceQuality(e, ReasonCodes.GenderConflict) : IdentityResults.Of(decision, evidence: e);
        var account = new EvidenceScore(ScoringPolicy.Note, ScoringRule.Identity(Pair(["DocAgree", "DobMonth", "OtherId", "NameNative"], Conclude), entityRecord: false),
            [ScoringRule.Condition(new SourceCondition(ListType.Sanction, ConditionStatus.Hit, ConditionBasis.Flag, [], LegalStage.Unknown, null, []))]);
        var decisionCodes = Enum.GetValues<IdentityDecision>().Select(EnumCodes.Code).Concat(Enum.GetValues<ScreeningAssessment>().Select(EnumCodes.Code))
            .Concat(Enum.GetValues<ConditionStatus>().Select(EnumCodes.Code)).ToHashSet();
        var displayNames = decisionCodes.SelectMany(CodeCatalog.Table.Entries).Select(e => e.Name).ToList();
        string[] bandWords = ["門檻", "BAND", "判定", "would be"];
        var codes = account.Identity.Items.Select(i => i.Code).OfType<string>().Concat(account.Identity.Applied)
            .Concat(account.Conditions.SelectMany(c => c.Items.Select(i => i.Code).OfType<string>().Concat(c.Applied))).ToList();

        Assert.NotEmpty(codes);
        Assert.NotEmpty(displayNames);
        Assert.All(codes, c => Assert.NotNull(CodeCatalog.Table.Find(c)));
        Assert.DoesNotContain(CodeCatalog.Table.All.Values.Select(e => e.Code), k => k.StartsWith("SCORE_BAND", StringComparison.Ordinal) || k.EndsWith("_BAND", StringComparison.Ordinal));
        Assert.Contains(RulesDecide, account.Note, StringComparison.Ordinal);
        var strings = Strings(JsonSerializer.SerializeToElement(account, AmlJson.Options)).Select(s => s.Replace(RulesDecide, "", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(strings, decisionCodes.Contains);
        Assert.All(strings, s => Assert.DoesNotContain(displayNames.Concat(bandWords), w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    private static IEnumerable<string> Strings(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => [e.GetString()!],
        JsonValueKind.Object => e.EnumerateObject().SelectMany(p => Strings(p.Value)),
        JsonValueKind.Array => e.EnumerateArray().SelectMany(Strings),
        _ => [],
    };
}
