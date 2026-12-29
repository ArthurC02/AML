using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.IdentityAdjudication;
using static Aml.Core.IdentityAdjudication.IdentityBasis;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.IdentityResults;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityResult), Rule = "identity-rules.md#outcomes")]
public class IdentityResultTests
{
    private static readonly Dictionary<string, Func<IdentityResult>> Ways = new()
    {
        ["validated gate rule"] = () => IdentityResult.ExcludedByGate(NoEvidence, GenderConflict),
        ["pending gate rule"] = () => IdentityResult.HeldByPendingRule(NoEvidence, ImpossibleRoleAtReportedEvent),
        ["downgraded gate rule"] = () => IdentityResult.HeldForSourceQuality(NoEvidence, FullDobConflict),
        ["suspect record"] = () => IdentityResult.HeldForSuspectRecord(NoEvidence, []),
        ["direct document"] = () => IdentityResult.MatchedDirectly(NoEvidence, DirectDocument),
        ["direct name and birth"] = () => IdentityResult.MatchedDirectly(NoEvidence, DirectNameBirth),
        ["direct document and birth"] = () => IdentityResult.MatchedDirectly(NoEvidence, DirectDocumentBirth),
        ["direct entity identifier"] = () => IdentityResult.MatchedDirectly(NoEvidence, DirectEntityIdentifier),
        ["stage 3, strong"] = () => Of(ProbableMatch, Stage3Rows.StrongSupport).WithNothingAgainst(),
        ["stage 3, no support"] = () => Undecided(),
        ["match by weight"] = () => Undecided().MatchedByWeight(Weight),
        ["no match by weight"] = () => Undecided().ExcludedByWeight(Weight),
        ["non-person record"] = () => IdentityResult.OnNonPersonRecord(NoEvidence, NonPersonSubjectReview),
        ["another entity identifier"] = () => IdentityResult.OnNonPersonRecord(NoEvidence, EntityIdentifierConflict, Stage3Rows.Conflict),

        ["pending rule excludes"] = () => IdentityResult.ExcludedByGate(NoEvidence, ImpossibleRoleAtReportedEvent),
        ["validated rule held without the downgrade"] = () => IdentityResult.HeldByPendingRule(NoEvidence, GenderConflict),
        ["pending rule downgraded"] = () => IdentityResult.HeldForSourceQuality(NoEvidence, ImpossibleRoleAtReportedEvent),
        ["stage 3 matches directly"] = () => IdentityResult.MatchedDirectly(NoEvidence, Stage3),
        ["the weight matches directly"] = () => IdentityResult.MatchedDirectly(NoEvidence, MatchByWeight),
        ["stage 3 without a reason"] = () => IdentityResult.AtStage3(NoEvidence, Stage3Rows.NoSupport, []),
        ["stage 3 with a concluding code"] = () => IdentityResult.AtStage3(NoEvidence, Stage3Rows.NoSupport, [FsWeightMatch]),
        ["stage 3 row 7"] = () => IdentityResult.AtStage3(NoEvidence, 7, [NoNonPrerequisiteSupport]),
        ["the weight over a hard conflict"] = () => IdentityResult.HeldByPendingRule(NoEvidence, ImpossibleRoleAtReportedEvent).MatchedByWeight(Weight),
        ["the weight over a direct match"] = () => IdentityResult.MatchedDirectly(NoEvidence, DirectDocument).ExcludedByWeight(Weight),
        ["a downgrade noted on a match"] = () => IdentityResult.MatchedDirectly(NoEvidence, DirectDocument).Noting([SourceQualityDowngrade]),
        ["another entity identifier at row 2"] = () => IdentityResult.OnNonPersonRecord(NoEvidence, EntityIdentifierConflict, Stage3Rows.UniqueIdentifier),
        ["the weight's exclusion noted on a match"] = () => IdentityResult.MatchedDirectly(NoEvidence, DirectDocument).Noting([FsWeightNoMatch]),
        ["a gate rule noted at stage 3"] = () => Undecided().Noting([GenderConflict]),
        ["a direct match held as a pending rule"] = () => IdentityResult.HeldByPendingRule(NoEvidence, DirectMatchOnDocument),
        ["the code of row 6 at row 2"] = () => IdentityResult.AtStage3(NoEvidence, Stage3Rows.UniqueIdentifier, [NoNonPrerequisiteSupport]),
    };

    [Theory]
    [InlineData("validated gate rule", ExcludedByGate, NoMatch, GenderConflict)]
    [InlineData("pending gate rule", HeldByPendingRule, Review, ImpossibleRoleAtReportedEvent)]
    [InlineData("downgraded gate rule", HeldForSourceQuality, Review, "FULL_DOB_CONFLICT,SOURCE_QUALITY_DOWNGRADE")]
    [InlineData("suspect record", HeldForSourceQuality, Review, SourceQualityDowngrade)]
    [InlineData("direct document", DirectDocument, Match, "DIRECT_DOCUMENT_MATCH,UNIQUE_IDENTIFIER_AGREEMENT")]
    [InlineData("direct name and birth", DirectNameBirth, Match, "DIRECT_NAME_BIRTH_MATCH")]
    [InlineData("direct document and birth", DirectDocumentBirth, Match, "DIRECT_DOCUMENT_BIRTH_MATCH,UNIQUE_IDENTIFIER_AGREEMENT")]
    [InlineData("direct entity identifier", DirectEntityIdentifier, Match, "DIRECT_ENTITY_IDENTIFIER_MATCH,ENTITY_IDENTIFIER_AGREEMENT")]
    [InlineData("stage 3, strong", Stage3, ProbableMatch, StrongSupportCombination)]
    [InlineData("stage 3, no support", Stage3, Review, NoNonPrerequisiteSupport)]
    [InlineData("match by weight", MatchByWeight, Match, "FS_WEIGHT_MATCH,NO_NON_PREREQUISITE_SUPPORT")]
    [InlineData("no match by weight", NoMatchByWeight, NoMatch, "FS_WEIGHT_NO_MATCH,NO_NON_PREREQUISITE_SUPPORT")]
    [InlineData("non-person record", NonPersonRecord, Review, NonPersonSubjectReview)]
    [InlineData("another entity identifier", NonPersonRecord, Review, EntityIdentifierConflict)]
    public void Each_way_gives_its_decision_and_reads_back_the_same(string way, IdentityBasis basis, IdentityDecision decision, string reasons)
    {
        var made = Ways[way]();
        var stored = JsonSerializer.Serialize(made, AmlJson.Options);
        var read = JsonSerializer.Deserialize<IdentityResult>(stored, AmlJson.Options)!;

        Assert.Equal((basis, decision, reasons), (made.Basis(), made.Decision, string.Join(',', made.ReasonCodes)));
        Assert.Equal((basis, stored), (read.Basis(), JsonSerializer.Serialize(read, AmlJson.Options)));
    }

    [Theory]
    [InlineData("pending rule excludes")]
    [InlineData("validated rule held without the downgrade")]
    [InlineData("pending rule downgraded")]
    [InlineData("stage 3 matches directly")]
    [InlineData("the weight matches directly")]
    [InlineData("stage 3 without a reason")]
    [InlineData("stage 3 with a concluding code")]
    [InlineData("stage 3 row 7")]
    [InlineData("the weight over a hard conflict")]
    [InlineData("the weight over a direct match")]
    [InlineData("a downgrade noted on a match")]
    [InlineData("another entity identifier at row 2")]
    [InlineData("the weight's exclusion noted on a match")]
    [InlineData("a gate rule noted at stage 3")]
    [InlineData("a direct match held as a pending rule")]
    [InlineData("the code of row 6 at row 2")]
    public void A_combination_no_rule_gives_cannot_be_made(string way) => Assert.Throws<InvalidOperationException>(() => Ways[way]());

    [Fact]
    public void A_list_changed_after_the_result_was_made_changes_nothing()
    {
        List<string> codes = [NoNonPrerequisiteSupport];
        var made = IdentityResult.AtStage3(NoEvidence, Stage3Rows.NoSupport, codes);
        codes[0] = FsWeightNoMatch;
        Assert.Equal((Stage3, NoNonPrerequisiteSupport), (made.Basis(), Assert.Single(made.ReasonCodes)));
    }

    [Theory]
    [InlineData("stage 3, no support", "decision", "\"MATCH\"")]
    [InlineData("stage 3, no support", "decision", "\"NO_MATCH\"")]
    [InlineData("stage 3, no support", "reasonCodes", "[]")]
    [InlineData("stage 3, no support", "reasonCodes", "[null]")]
    [InlineData("stage 3, no support", "strongWithoutConcludingRule", "true")]
    [InlineData("stage 3, no support", "evidence", "null")]
    [InlineData("direct document", "decision", "\"REVIEW\"")]
    [InlineData("direct document", "hardConflict", "\"GENDER_CONFLICT\"")]
    [InlineData("stage 3, strong", "hardConflict", "\"GENDER_CONFLICT\"")]
    [InlineData("downgraded gate rule", "decision", "\"NO_MATCH\"")]
    [InlineData("validated gate rule", "reasonCodes", "[\"DIRECT_DOCUMENT_MATCH\"]")]
    [InlineData("no match by weight", "matchWeight", "null")]
    public void A_stored_result_that_contradicts_itself_is_not_read(string way, string member, string value)
    {
        var stored = JsonSerializer.SerializeToNode(Ways[way](), AmlJson.Options)!.AsObject();
        stored[member] = JsonNode.Parse(value);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<IdentityResult>(stored, AmlJson.Options));
    }

    [Theory]
    [InlineData("validated gate rule", "decision", "\"REVIEW\"", HeldByPendingRule, false)]
    [InlineData("pending gate rule", "decision", "\"NO_MATCH\"", ExcludedByGate, true)]
    [InlineData("stage 3, no support", "stage3Row", "7", Stage3, false)]
    [InlineData("stage 3, no support", "decision", "\"PROBABLE_MATCH\"", Stage3, false)]
    [InlineData("another entity identifier", "stage3Row", "5", NonPersonRecord, false)]
    public void A_result_stored_under_other_rules_keeps_its_basis(string way, string member, string value, IdentityBasis basis, bool automatic)
    {
        var stored = JsonSerializer.SerializeToNode(Ways[way](), AmlJson.Options)!.AsObject();
        stored[member] = JsonNode.Parse(value);
        var read = JsonSerializer.Deserialize<IdentityResult>(stored, AmlJson.Options)!;
        Assert.Equal((basis, automatic), (read.Basis(), read.IsExcludedByAutomaticRule()));
    }
}
