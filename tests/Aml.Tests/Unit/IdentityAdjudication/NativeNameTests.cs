using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NativeNames), Rule = "identity-rules.md#native-script-name-conflict")]
public class NativeNameTests
{
    private const string Roman = "Chang Wen-Hua";

    private static Evidence Name(ComparisonStatus status, string? detail = null) => new(EvidenceGroup.Name, Direction.Prerequisite, status, Detail: detail);

    [Theory]
    [InlineData("張文華/Chang Wen-Hua", "Chang Wen-Hua/章文華", "張文華|章文華")]
    [InlineData("張文華/Chang Wen-Hua", "Zhang Wenhua/章文華", "張文華|章文華")]
    [InlineData("張文華/Chang Wen-Hua/章大明", "Chang Wen-Hua/章文華", "張文華|章文華")]
    [InlineData("張文華/Chang Wen-Hua", "Chang Wen-Hua", "")]
    [InlineData("Chang Wen-Hua", "Chang Wen-Hua/章文華", "")]
    [InlineData("張文華/Chang Wen-Hua", "Chang Wen-Hua/章?華", "")]
    [InlineData("張華/Chang Hua", "Chang Hua/張文華", "")]
    [InlineData("張文華/Chang Wen-Hua", "Chang Wen-Hua/章華明德", "")]
    [InlineData("張文華/Chang Wen-Hua", "Lin Mei-Ling/章文華", "")]
    public void The_conflict_and_its_boundaries(string customer, string profile, string expected)
    {
        var s = customer.Split('/');
        var p = profile.Split('/');
        var (status, detail) = Core.SharedKernel.Normalization.NameForms.NameComparison.CompareNames(s, p);
        var found = NativeNames.Find(s, p, Name(status, detail));
        Assert.Equal(expected, found is var (c, n) ? $"{c}|{n}" : "");
    }

    [Theory]
    [InlineData("a variant the name comparison folds", "杰傑")]
    [InlineData("a pair only the table holds", "涌湧")]
    [InlineData("two characters that share a third", "豔艷")]
    [InlineData("a surname the name comparison keeps apart", "后後")]
    public void A_possibly_same_character_silences_the_signal(string _, string pair)
    {
        string[] s = [$"林{pair[0]}明", "Lin Chih-Ming"], p = ["Lin Chih-Ming", $"林{pair[1]}明"];
        Assert.Null(NativeNames.Find(s, p, Name(ComparisonStatus.Exact)));
        Assert.Null(NativeNames.Find(p, s, Name(ComparisonStatus.Exact)));
    }

    [Fact]
    public void A_homophone_that_is_no_variant_still_signals() =>
        Assert.Equal<(string, string)?>(("林志明", "林智銘"), NativeNames.Find(["林志明", "Lin Chih-Ming"], ["Lin Chih-Ming", "林智銘"], Name(ComparisonStatus.Exact)));

    [Theory]
    [InlineData("row4", "章文華", 5, IdentityDecision.Review, new[] { "PARTIAL_SUPPORT_ONLY", "NATIVE_NAME_CONFLICT", "NO_BILATERAL_DIRECT_IDENTIFIER" })]
    [InlineData("row4", "張文華", 4, IdentityDecision.ProbableMatch, new[] { "CONSISTENT_AT_AVAILABLE_PRECISION", "NO_BILATERAL_DIRECT_IDENTIFIER" })]
    [InlineData("row3", "章文華", 5, IdentityDecision.Review, new[] { "PARTIAL_SUPPORT_ONLY", "NATIVE_NAME_CONFLICT" })]
    [InlineData("row3", "張文華", 3, IdentityDecision.ProbableMatch, new[] { "STRONG_SUPPORT_COMBINATION", "COMMON_NAME_NO_DIRECT_MATCH" })]
    [InlineData("row2", "章文華", 2, IdentityDecision.ProbableMatch, new[] { "UNIQUE_IDENTIFIER_AGREEMENT", "NATIVE_NAME_CONFLICT" })]
    [InlineData("row6", "章文華", 6, IdentityDecision.Review, new[] { "NO_NON_PREREQUISITE_SUPPORT", "NATIVE_NAME_CONFLICT", "NO_BILATERAL_DIRECT_IDENTIFIER" })]
    public void Stage_3_with_the_conflict(string shape, string profileNative, int row, IdentityDecision decision, string[] reasons)
    {
        var (customer, listed) = (Customer("張文華", Roman), Listed(Roman, profileNative));
        var sameYear = listed with { DatesOfBirth = [new(1980)] };
        var (s, p) = shape switch
        {
            "row4" => (customer, sameYear),
            "row3" => (customer with { ReferenceNumber = "R1" }, listed with { DatesOfBirth = [Born], OtherIdentifiers = [new OtherIdentifier("Ref", "R1")] }),
            "row2" => (customer with { Identification = NationalId }, sameYear with { Identifications = [NationalId] }),
            _ => (customer, listed),
        };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((row, decision, (string?)null), (r.Stage3Row, r.Decision, r.HardConflict));
        Assert.Equal(reasons, r.ReasonCodes);
    }
}
