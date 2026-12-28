using System.Text.Json;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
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
        var s = ScoringRule.Condition(new SourceCondition(ListType.Pep, status, basis, [], LegalStage.Unknown, null, "v", []));
        var item = Assert.Single(s.Items);
        Assert.Equal((ListType.Pep, D(points), code, "PEP", SourceKind.OfficialList), (s.Type, s.Total, item.Code, item.Of, item.Source));
    }

    [Theory]
    [InlineData(LegalStage.Indicted, true, SourceKind.AllowlistedNews, "48")]
    [InlineData(LegalStage.Indicted, true, SourceKind.PressRelease, "64")]
    [InlineData(LegalStage.Alleged, true, SourceKind.AllowlistedNews, "30")]
    [InlineData(LegalStage.Convicted, true, SourceKind.CourtJudgment, "100")]
    [InlineData(LegalStage.Wanted, true, SourceKind.CourtJudgment, "90")]
    [InlineData(LegalStage.Acquitted, true, SourceKind.CourtJudgment, "10")]
    [InlineData(LegalStage.Dismissed, true, SourceKind.CourtJudgment, "10")]
    [InlineData(LegalStage.Convicted, false, SourceKind.CourtJudgment, "0")]
    public void A_source_person_scores_stage_times_reliability(LegalStage stage, bool suspect, SourceKind source, string points)
    {
        var s = ScoringRule.SourcePerson(stage, suspect, source);
        Assert.Equal((D(points), "SCORE_CONDITION_STAGE"), (s.Total, Assert.Single(s.Items).Code));
    }

    [Theory]
    [InlineData(LegalStage.Unknown, SourceKind.CourtJudgment)]
    [InlineData(null, SourceKind.AllowlistedNews)]
    public void An_unknown_stage_is_listed_and_scores_nothing(LegalStage? stage, SourceKind source)
    {
        var s = ScoringRule.SourcePerson(stage, suspect: true, source);
        Assert.Equal((0m, 0), (s.Total, s.Items.Count));
        Assert.Equal(["SCORE_CONDITION_STAGE_UNKNOWN"], s.Applied);
    }

    [Theory]
    [InlineData(ConditionStatus.Hit, LegalStage.Indicted, false, "48")]
    [InlineData(ConditionStatus.NotHit, LegalStage.Indicted, true, "0")]
    public void A_document_person_condition_scores_its_stage_at_the_news_factor(ConditionStatus status, LegalStage stage, bool notSuspect, string points)
    {
        var c = new SourceCondition(ListType.AdverseMedia, status, ConditionBasis.DocumentReading, [], stage, null, "v", notSuspect ? [SourceConditions.DocumentPersonNotSuspect] : []);
        var s = ScoringRule.Condition(c);
        var item = Assert.Single(s.Items);
        Assert.Equal((ListType.AdverseMedia, D(points), "INDICTED", SourceKind.AllowlistedNews), (s.Type, s.Total, item.Of, item.Source));
    }

    [Fact]
    public void The_account_carries_the_policy_its_approval_and_the_note_and_a_document_record_counts_at_the_news_factor()
    {
        var conditions = new[] { new SourceCondition(ListType.Pep, ConditionStatus.Hit, ConditionBasis.Flag, [], LegalStage.Unknown, null, "v", []) };
        var list = ScoringRule.Account(ScoringRule.Identity(Pair(["DobYear"]), entityRecord: false, ScoringRule.RecordSource(ProfileKey.Of("DJ:1"))), conditions);
        Assert.Equal(("score-proposal-0.4", "PROPOSED", ScoringRule.Note, 8m), (list.PolicyVersion, list.Approval, list.Note, list.Identity.Total));
        Assert.Equal((ListType.Pep, 100m), (Assert.Single(list.Conditions).Type, list.Conditions[0].Total));
        Assert.Equal(4.8m, ScoringRule.Identity(Pair(["DobYear"]), entityRecord: false, ScoringRule.RecordSource(ProfileKey.Of($"WEB:{new string('a', 64)}-1"))).Total);
    }

    private const string RulesDecide = "身分與名單條件由規則判定，結論與理由碼見上方，分數不判定任何結果。";

    [Theory]
    [InlineData(IdentityDecision.Review, new[] { ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade })]
    [InlineData(IdentityDecision.Match, new[] { DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement })]
    [InlineData(IdentityDecision.NoMatch, new[] { ReasonCodes.FsWeightNoMatch })]
    public void The_account_carries_no_decision_wording(IdentityDecision decision, string[] reasons)
    {
        var hard = reasons.Contains(ReasonCodes.GenderConflict) ? ReasonCodes.GenderConflict : null;
        var account = ScoringRule.Account(ScoringRule.Identity(Pair(["DocAgree", "DobMonth", "OtherId", "NameNative"], hard, decision, reasons), entityRecord: false),
            [new SourceCondition(ListType.Sanction, ConditionStatus.Hit, ConditionBasis.Flag, [], LegalStage.Unknown, null, "v", [])]);
        var decisionCodes = Enum.GetValues<IdentityDecision>().Select(EnumCodes.Code).Concat(Enum.GetValues<ScreeningAssessment>().Select(EnumCodes.Code))
            .Concat(Enum.GetValues<ConditionStatus>().Select(EnumCodes.Code)).ToHashSet();
        var displayNames = decisionCodes.SelectMany(CodeCatalog.Entries).Select(e => e.Name).ToList();
        string[] bandWords = ["門檻", "BAND", "判定", "would be"];
        var codes = account.Identity.Items.Select(i => i.Code).OfType<string>().Concat(account.Identity.Applied)
            .Concat(account.Conditions.SelectMany(c => c.Items.Select(i => i.Code).OfType<string>().Concat(c.Applied))).ToList();

        Assert.NotEmpty(codes);
        Assert.NotEmpty(displayNames);
        Assert.All(codes, c => Assert.NotNull(CodeCatalog.Find(c)));
        Assert.DoesNotContain(CodeCatalog.All.Values.Select(e => e.Code), k => k.StartsWith("SCORE_BAND", StringComparison.Ordinal) || k.EndsWith("_BAND", StringComparison.Ordinal));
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
