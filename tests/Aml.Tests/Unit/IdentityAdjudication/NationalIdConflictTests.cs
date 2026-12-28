using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.Identifications;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NationalIdComparison))]
public class NationalIdConflictTests
{
    private const int Row1 = Stage3Rows.Conflict;
    private const int Row6 = Stage3Rows.NoSupport;
    private const string Far = "A124556788";

    private static readonly ScreenedSubject Holder = Customer() with { Identification = NationalId };

    private static SourceProfile Holding(params string[] numbers) => Listed() with { Identifications = [.. numbers.Select(n => NationalId with { Number = n })] };

    private static readonly ScreenedSubject Stated = Customer() with { Identification = StatedId };

    private static SourceProfile HoldingStated(params string[] numbers) => Listed() with { Identifications = [.. numbers.Select(n => StatedId with { Number = n })] };

    private static ScreenedSubject Numbered(string number) => Holder with { Identification = NationalId with { Number = number } };

    public static TheoryData<string, ScreenedSubject, SourceProfile, IdentityDecision, string?, int?> Cells { get; } = new()
    {
        { "both valid, at least three positions apart", Stated, HoldingStated(Far), NoMatch, NationalIdConflict, null },
        { "no country on either side", Holder, Holding(Far), NoMatch, NationalIdConflict, null },
        { "customer country missing", Holder, HoldingStated(Far), NoMatch, NationalIdConflict, null },
        { "Profile country missing", Stated, Holding(Far), NoMatch, NationalIdConflict, null },
        { "no customer birth date", Stated with { DateOfBirth = null }, HoldingStated(Far), NoMatch, NationalIdConflict, null },
        { "full birth date agrees", Stated, HoldingStated(Far) with { DatesOfBirth = [Born] }, Review, NationalIdConflict, null },
        { "a far birth date first", Stated, HoldingStated(Far) with { DatesOfBirth = [new(1960)] }, NoMatch, DobConflict, null },
        { "scattered Profile birth dates", Stated, HoldingStated(Far) with { DatesOfBirth = [new(1979, 1, 1), new(1960, 1, 1), new(1990, 1, 1)] }, NoMatch, NationalIdConflict, null },
        { "entity record", Stated, HoldingStated(Far) with { RecordType = "Entity" }, Review, null, null },
        { "Profile number masked",Stated, HoldingStated("A123***89"), Review, null, Row6 },
        { "Profile number with a wrong check digit", Stated, HoldingStated("A123456788"), Review, null, Row6 },
        { "a masked Profile number beside a different one", Stated, HoldingStated(Far, "A123***89"), Review, null, Row1 },
        { "a mistyped Profile number beside a different one", Stated, HoldingStated(Far, "A123456788"), Review, null, Row1 },
        { "customer number masked", Stated with { Identification = StatedId with { Number = "A123***89" } }, HoldingStated(Far), Review, null, Row6 },
        { "customer number with a wrong check digit", Stated with { Identification = StatedId with { Number = "A123456788" } }, HoldingStated(Far), Review, null, Row6 },
        { "customer number of another country", Stated with { Identification = StatedId with { IssuingCountry = "JP" } }, HoldingStated(Far), Review, null, Row6 },
        { "Profile number of another country", Stated, Listed() with { Identifications = [new("TW_NATIONAL_ID", Far, "JP")] }, Review, null, Row6 },
        { "passport numbers differ", Stated with { Identification = Passport }, Listed() with { Identifications = [Passport with { Number = "P00654321" }] }, Review, null, Row1 },
        { "entity subject", Stated with { PartyType = "法人" }, HoldingStated(Far), Review, null, Row1 },
    };

    [Theory]
    [MemberData(nameof(Cells))]
    public void A_materially_different_valid_national_id_concludes_no_match(string cell, ScreenedSubject s, SourceProfile p, IdentityDecision decision, string? hard, int? row)
    {
        var r = IdentityDecisionPolicy.Decide(s, p);
        var document = r.Evidence[EvidenceGroup.Document];
        Assert.Equal((cell, decision, hard, row), (cell, r.Decision, r.HardConflict, r.Stage3Row));
        if (hard is not null) Assert.Equal(decision == Review ? [hard, SourceQualityDowngrade] : [hard], r.ReasonCodes);
        if (hard == NationalIdConflict) Assert.Equal((Direction.Conflict, NationalIdConflict), (document.Direction, document.Detail));
        if (row == Row1) Assert.Equal(DocumentIdentityConflict, r.ReasonCodes[0]);
    }

    [Theory]
    [InlineData("A123656789")]
    [InlineData("A123456798")]
    public void One_or_two_differing_positions_stay_a_pending_document_conflict(string other)
    {
        Assert.True(TaiwanIds.IsNationalId(other));
        var r = IdentityDecisionPolicy.Decide(Holder, Holding(other));
        Assert.Equal((Review, null, Row1), (r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal([DocumentIdentityConflict], r.ReasonCodes);
    }

    [Theory]
    [InlineData("A124556788#")]
    [InlineData("A800000014")]
    public void A_mask_the_loose_key_drops_or_a_non_citizens_number_is_missing_as_a_national_id(string number)
    {
        var r = IdentityDecisionPolicy.Decide(Holder, Holding(number));
        Assert.Equal((Review, null, Row6, ProfileMissing), (r.Decision, r.HardConflict, r.Stage3Row, r.Evidence[EvidenceGroup.Document].Status));
    }

    public static TheoryData<string, ScreenedSubject, SourceProfile, string?, int?> Contradictions() => new()
    {
        { "two distinct far Profile numbers", Holder, Holding(Far, "C156456782"), NationalIdConflict, null },
        { "two distinct close Profile numbers", Holder, Holding("B123456780", "C123456781"), null, Row1 },
        { "two Profile numbers, one equal", Holder, Holding(Far, NationalId.Number), null, null },
        { "Profile gender digit disagrees", Holder, Holding("A224456785"), NationalIdConflict, null },
        { "Profile gender digit disagrees on a close number", Holder, Holding("A223456781"), null, Row1 },
        { "customer gender digit disagrees", Numbered("A224456785"), Holding(NationalId.Number), NationalIdConflict, null },
        { "customer gender digit disagrees, Profile has no number", Numbered("A224456785"), Listed(), null, null },
    };

    [Theory]
    [MemberData(nameof(Contradictions))]
    public void Contradictory_national_id_data_is_held_for_review(string cell, ScreenedSubject s, SourceProfile p, string? hard, int? row)
    {
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((cell, Review, hard, row), (cell, r.Decision, r.HardConflict, r.Stage3Row));
        var first = hard ?? (row is null ? null : DocumentIdentityConflict);
        Assert.Equal(first is null ? [SourceQualityDowngrade] : [first, SourceQualityDowngrade], r.ReasonCodes);
    }

    [Theory]
    [InlineData("Reference", Far, "ID: A123456789", true)]
    [InlineData("Reference", Far, "XA123456789Z7", true)]
    [InlineData("National ID", Far, "a123456789.", true)]
    [InlineData("Reference", Far, "ID: B123456780", false)]
    [InlineData("Reference", Far, "ID: A12345?6789", false)]
    [InlineData("PASSPORT", Far, "ID A123456789", true)]
    [InlineData("ID CARD", "B123456780", "Ａ１２３４５６７８９", true)]
    [InlineData("TW_NATIONAL_ID", Far, "ID A123456789", true)]
    [InlineData("NOTES", Far, "ID A123456789", false)]
    [InlineData("NAMES", Far, "A123456789", false)]
    public void The_customer_number_written_in_any_document_or_identifier_cancels_the_conflict(string where, string national, string written, bool cancelled)
    {
        var p = Holding(national);
        p = where switch
        {
            "Reference" or "National ID" => p with { OtherIdentifiers = [new OtherIdentifier(where, written)] },
            "TW_NATIONAL_ID" => p with { Identifications = [.. p.Identifications!, new PartyIdentification(where, written)] },
            "NOTES" => p with { Notes = Notes(written) },
            "NAMES" => p with { Names = ["張文華", written] },
            _ => p with { Identifications = [.. p.Identifications!, new PartyIdentification(where, written, "TW")] },
        };
        Assert.True(TaiwanIds.IsNationalId(national) && TaiwanIds.IsNationalId(NationalId.Number));
        var ids = NationalIdComparison.CompareNationalIds(Holder, p);
        var r = IdentityDecisionPolicy.Decide(Holder, p);
        var document = r.Evidence[EvidenceGroup.Document];
        Assert.Equal((cancelled, !cancelled), (ids.SharesNumber, ids.Conflict));
        Assert.Equal(cancelled ? (Review, null, Row6) : (NoMatch, NationalIdConflict, null), (r.Decision, r.HardConflict, r.Stage3Row));
        if (cancelled) Assert.Equal((Uncertain, Direction.Neutral, Strength.None), (document.Status, document.Direction, document.Strength));
        Assert.DoesNotContain(DecisionContrast.Of(r, new(Holder, p, [])), c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Conflict });
    }

    [Theory]
    [InlineData("ID: A123456789", ProbableMatch, Stage3Rows.StrongSupport)]
    [InlineData(null, Review, null)]
    public void A_cancelled_conflict_leaves_the_pair_to_the_rest_of_the_evidence(string? written, IdentityDecision decision, int? row)
    {
        var s = Customer("Chang Wen-hua") with { Identification = NationalId, ReferenceNumber = "R39284" };
        var p = Holding(Far) with
        {
            Names = ["Chang Wen-hua"],
            DatesOfBirth = [Born],
            OtherIdentifiers = [new("Reference", "R39284"), .. written is null ? [] : new[] { new OtherIdentifier("Reference", written) }],
        };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((decision, row, written is null), (r.Decision, r.Stage3Row, r.ReasonCodes.Contains(NationalIdConflict)));
    }

    [Theory]
    [InlineData("A123456789", Gender.Female, true)]
    [InlineData("A223456781", Gender.Male, true)]
    [InlineData("A123456789", Gender.Male, false)]
    [InlineData("A223456781", Gender.Female, false)]
    [InlineData("A123456789", (Gender)2, false)]
    [InlineData("A223456781", (Gender)2, false)]
    [InlineData("A123456789", null, false)]
    public void A_gender_digit_contradicts_only_the_opposite_stated_gender(string number, Gender? stated, bool suspect)
    {
        Assert.Equal(suspect, NationalIdComparison.CompareNationalIds(Numbered(number) with { Gender = stated }, Listed() with { Gender = null }).Suspect);
        Assert.Equal(suspect, NationalIdComparison.CompareNationalIds(Customer() with { Gender = null }, Holding(number) with { Gender = stated }).Suspect);
    }

    [Theory]
    [InlineData("A123456789", 0, false)]
    [InlineData("A123656789", 1, false)]
    [InlineData("A123456798", 2, false)]
    [InlineData(Far, 3, true)]
    [InlineData("B234567894", 10, true)]
    public void Three_differing_positions_are_a_material_difference(string other, int positions, bool material)
    {
        var (own, read) = (TaiwanNationalId.Read("A123456789")!.Value, TaiwanNationalId.Read(other)!.Value);
        Assert.Equal((positions, material), (own.DifferingPositions(read), own.IsMateriallyDifferent(read)));
        Assert.Equal((positions, material), (read.DifferingPositions(own), read.IsMateriallyDifferent(own)));
    }
}
