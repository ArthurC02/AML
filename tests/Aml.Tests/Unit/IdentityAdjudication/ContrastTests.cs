using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>wouldChangeIf: stage 3 re-run with a document or full DOB assumed to agree or conflict.</summary>
[Unit(typeof(DecisionContrast), typeof(IdentityDecisionPolicy))]
public class ContrastTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);

    private static ScreenedSubject Subject(PartialDate? dob = null, Document? document = null, IReadOnlyList<Employment>? jobs = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob ?? Born, ["TW"], document, null, null, null, [], [], jobs);

    private static SourceProfile Profile(PartialDate[]? dobs = null, Gender gender = Gender.Male) =>
        new(ProfileKey.Of("DJ:1"), gender, ["張文華"], dobs ?? [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    private static void Check(int row, string[] expected, ScreenedSubject s, SourceProfile p)
    {
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal(row, r.Stage3Row);
        Assert.Equal(expected, DecisionContrast.Of(r, s, p, []).Select(c => $"{c.Field}:{c.Assumption}→{c.Stage3Row}:{c.ReasonCode}"));
    }

    private const string DocAgree = $"Document:Agree→:{DirectDocumentMatch.Reason}"; // the direct match, no row
    private const string DocConflict = $"Document:Conflict→1:{ReasonCodes.DocumentIdentityConflict}";
    private const string DobAgreeRow4 = $"DateOfBirth:Agree→4:{ReasonCodes.ConsistentAtAvailablePrecision}";
    private const string DobConflict = $"DateOfBirth:Conflict→:{ReasonCodes.FullDobConflict}"; // stage 1, no row

    [Fact]
    public void Row_6_lists_all_four_assumptions()
    {
        Check(6, [DocAgree, DocConflict, DobAgreeRow4, DobConflict], Subject(), Profile());
        Assert.Equal(
            [
                $"若同類證件相符：身分判斷為證件直接相符 {DirectDocumentMatch.Reason}（MATCH）",
                $"若同類證件不符：身分判斷移至第三階段第 1 列 {ReasonCodes.DocumentIdentityConflict}",
                $"若完整出生日期相符：身分判斷移至第三階段第 4 列 {ReasonCodes.ConsistentAtAvailablePrecision}",
                $"若完整出生日期相差逾 2 年：身分判斷為第一階段硬衝突 {ReasonCodes.FullDobConflict}",
            ],
            DecisionContrast.Of(IdentityDecisionPolicy.Decide(Subject(), Profile()), Subject(), Profile(), []).Select(c => c.Text));
    }

    [Fact]
    public void Row_4_leaves_out_the_assumption_that_keeps_it_on_row_4() =>
        Check(4, [DocAgree, DocConflict, DobConflict], Subject(), Profile([new(1980)]));

    [Fact]
    public void Row_3_with_a_full_dob_on_both_sides_lists_only_the_document()
    {
        var jobs = new[] { new Employment("宏遠投資", "經理", new PartialDate(2015), new PartialDate(2020)) };
        var p = Profile([Born]) with { Roles = [new ProfileRole("經理", "宏遠投資", new PartialDate(2016), new PartialDate(2019))] };
        Check(3, [DocAgree, DocConflict], Subject(jobs: jobs), p);
    }

    // Where the direct match would not hold on the rest of the evidence, an agreeing document is row 2.
    [Theory]
    [InlineData("model-read person")]
    [InlineData("death before account opening")]
    public void An_agreeing_document_is_row_2_where_the_direct_match_would_not_hold(string why)
    {
        var (s, p) = why == "model-read person"
            ? (Subject(), Profile() with { Findings = [Findings.ModelRead] })
            : (Subject() with { AccountOpenedOn = new PartialDate(2020, 1, 1) }, Profile() with { DateOfDeath = new PartialDate(2010, 1, 1) });
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal(6, r.Stage3Row);
        var agree = Assert.Single(DecisionContrast.Of(r, s, p, []), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
        Assert.Equal((2, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement), (agree.Stage3Row, agree.Decision, agree.ReasonCode));
    }

    // The stage 1 contrast explicitly assumes a valid Profile ID at least three positions away.
    [Theory]
    [InlineData("valid, country not stated, row 6", "A123456789", false, 6, IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict, false)]
    [InlineData("valid, agreeing full DOB (row 3) downgrades it", "A123456789", true, 3, IdentityDecision.Review, ReasonCodes.NationalIdConflict, false)]
    [InlineData("wrong check digit", "A123456788", false, 6, IdentityDecision.Review, ReasonCodes.DocumentIdentityConflict, false)]
    [InlineData("valid, the Profile already holds a national ID stated another country", "A123456789", false, 6, IdentityDecision.Review, ReasonCodes.DocumentIdentityConflict, true)]
    public void A_conflicting_national_id_is_the_stage_1_rule_where_it_would_apply(string why, string number, bool fullDob,
        int row, IdentityDecision decision, string code, bool profileIdOtherCountry)
    {
        var jobs = new[] { new Employment("宏遠投資", "經理", new PartialDate(2015), new PartialDate(2020)) };
        var s = Subject(document: new("TW_NATIONAL_ID", number), jobs: fullDob ? jobs : null);
        var p = Profile(fullDob ? [Born] : null);
        if (fullDob) p = p with { Roles = [new ProfileRole("經理", "宏遠投資", new PartialDate(2016), new PartialDate(2019))] };
        if (profileIdOtherCountry) p = p with { Documents = [new("TW_NATIONAL_ID", "B123456780", "JP")] };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal(row, r.Stage3Row);
        var conflict = Assert.Single(DecisionContrast.Of(r, s, p, []), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Conflict });
        Assert.Equal((code == ReasonCodes.NationalIdConflict ? null : 1, decision, code), (conflict.Stage3Row, conflict.Decision, conflict.ReasonCode));
        Assert.Equal(code != ReasonCodes.NationalIdConflict ? $"若同類證件不符：身分判斷移至第三階段第 1 列 {ReasonCodes.DocumentIdentityConflict}"
            : decision == IdentityDecision.NoMatch ? $"若有效身分證字號至少三個字元不同且與名單性別不矛盾：身分判斷為第一階段硬衝突 {ReasonCodes.NationalIdConflict}"
            : $"若有效身分證字號至少三個字元不同且與名單性別不矛盾：第一階段硬衝突 {ReasonCodes.NationalIdConflict}，因來源品質降級仍需覆核", conflict.Text);
        Assert.NotEmpty(why);
    }

    [Fact]
    public void Hypothetical_national_ID_agreement_does_not_conclude_if_the_gender_digit_would_contradict_the_Profile()
    {
        var s = Subject(document: new("TW_NATIONAL_ID", "A224456785")) with { Gender = null };
        var p = Profile();
        var result = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal(6, result.Stage3Row);
        var agree = Assert.Single(DecisionContrast.Of(result, s, p, []), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Agree });
        Assert.Equal((null, IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade, $"若同類證件相符：因來源品質降級仍需覆核 {ReasonCodes.SourceQualityDowngrade}"),
            (agree.Stage3Row, agree.Decision, agree.ReasonCode, agree.Text));
    }

    public static TheoryData<string, ScreenedSubject, SourceProfile> Empty() => new()
    {
        { "row 1", Subject(), Profile([new(1970, 1, 2)]) },
        { "row 2", Subject(document: new("PASSPORT", "P00123456", "TW")), Profile() with { Documents = [new("PASSPORT", "P00123456", "TW")] } },
        { "hard conflict", Subject(new PartialDate(2000, 3, 1)), Profile() with { Roles = [new ProfileRole("經理", "宏遠投資", new PartialDate(2010, 1, 5))] } },
        { "opposite genders", Subject(), Profile([new(1980)], Gender.Female) }, // GENDER_CONFLICT closes it at stage 1
        { "non-Person", Subject(), Profile() with { RecordType = "Entity" } },
        { "scattered DOBs", Subject(), Profile([new(1980), new(1985), new(1990)]) },
    };

    [Theory]
    [MemberData(nameof(Empty))]
    public void Nothing_is_listed(string why, ScreenedSubject s, SourceProfile p)
    {
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.True(why != "scattered DOBs" || r.Stage3Row == 6, "the scattered-DOB case must reach the DOB check, not stop on its row");
        Assert.Empty(DecisionContrast.Of(r, s, p, []));
    }
}
