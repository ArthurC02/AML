using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NativeNames))]
public class NativeNameTests
{
    private const string Roman = "Chang Wen-Hua";

    private static ScreenedSubject Customer(string[] names, PartyIdentification? identification = null, string? reference = null) =>
        new(SubjectRole.Customer, null, names, Gender.Male, new PartialDate(1980, 5, 20), ["TW"], identification, reference, null, null, [], []);

    private static SourceProfile Profile(string[] names, PartialDate[]? dobs = null, PartyIdentification? identification = null, string? reference = null) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, names, dobs ?? [new PartialDate(1980)], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], [], Identifications: identification is null ? null : [identification], OtherIdentifiers: reference is null ? null : [new OtherIdentifier("Ref", reference)]);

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
    [InlineData("杰傑"), InlineData("万萬"), InlineData("团團"), InlineData("勋勳"), InlineData("广廣"), InlineData("愿願")]
    [InlineData("艳豔"), InlineData("艳艷"), InlineData("豔艷"), InlineData("涌湧"), InlineData("启啟"), InlineData("启啓"), InlineData("啟啓")]
    [InlineData("为為"), InlineData("为爲"), InlineData("為爲"), InlineData("裏裡"), InlineData("眞真"), InlineData("衞衛"), InlineData("樑梁")]
    [InlineData("淩凌"), InlineData("産產"), InlineData("滙匯"), InlineData("敎教"), InlineData("髙高"), InlineData("邨村"), InlineData("沢澤")]
    [InlineData("広廣"), InlineData("余餘"), InlineData("于於"), InlineData("云雲"), InlineData("范範"), InlineData("沈瀋"), InlineData("姜薑")]
    [InlineData("游遊"), InlineData("岳嶽"), InlineData("肖蕭"), InlineData("里裡"), InlineData("里裏"), InlineData("后後"), InlineData("松鬆")]
    [InlineData("谷穀"), InlineData("涂塗")]
    public void A_possibly_same_character_silences_the_signal(string pair)
    {
        string[] s = [$"林{pair[0]}明", "Lin Chih-Ming"], p = ["Lin Chih-Ming", $"林{pair[1]}明"];
        Assert.Null(NativeNames.Find(s, p, Name(ComparisonStatus.Exact)));
        Assert.Null(NativeNames.Find(p, s, Name(ComparisonStatus.Exact)));
    }

    [Fact]
    public void A_homophone_that_is_no_variant_still_signals() =>
        Assert.Equal<(string, string)?>(("林志明", "林智銘"), NativeNames.Find(["林志明", "Lin Chih-Ming"], ["Lin Chih-Ming", "林智銘"], Name(ComparisonStatus.Exact)));

    private static readonly PartyIdentification Id = new("TW_NATIONAL_ID", "A123456789");

    [Theory]
    [InlineData("row4", "章文華", 5, IdentityDecision.Review, new[] { "PARTIAL_SUPPORT_ONLY", "NATIVE_NAME_CONFLICT", "NO_BILATERAL_DIRECT_IDENTIFIER" })]
    [InlineData("row4", "張文華", 4, IdentityDecision.ProbableMatch, new[] { "CONSISTENT_AT_AVAILABLE_PRECISION", "NO_BILATERAL_DIRECT_IDENTIFIER" })]
    [InlineData("row3", "章文華", 5, IdentityDecision.Review, new[] { "PARTIAL_SUPPORT_ONLY", "NATIVE_NAME_CONFLICT" })]
    [InlineData("row3", "張文華", 3, IdentityDecision.ProbableMatch, new[] { "STRONG_SUPPORT_COMBINATION", "COMMON_NAME_NO_DIRECT_MATCH" })]
    [InlineData("row2", "章文華", 2, IdentityDecision.ProbableMatch, new[] { "UNIQUE_IDENTIFIER_AGREEMENT", "NATIVE_NAME_CONFLICT" })]
    [InlineData("row6", "章文華", 6, IdentityDecision.Review, new[] { "NO_NON_PREREQUISITE_SUPPORT", "NATIVE_NAME_CONFLICT", "NO_BILATERAL_DIRECT_IDENTIFIER" })]
    public void Stage_3_with_the_conflict(string shape, string profileNative, int row, IdentityDecision decision, string[] reasons)
    {
        var full = new PartialDate(1980, 5, 20);
        var (s, p) = shape switch
        {
            "row4" => (Customer(["張文華", Roman]), Profile([Roman, profileNative])),
            "row3" => (Customer(["張文華", Roman], reference: "R1"), Profile([Roman, profileNative], [full], reference: "R1")),
            "row2" => (Customer(["張文華", Roman], identification: Id), Profile([Roman, profileNative], identification: Id)),
            _ => (Customer(["張文華", Roman]), Profile([Roman, profileNative], [])),
        };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((row, decision, (string?)null), (r.Stage3Row, r.Decision, r.HardConflict));
        Assert.Equal(reasons, r.ReasonCodes);
    }
}
