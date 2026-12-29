using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Tests.EntityInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(EntityDecision), Rule = "identity-rules.md#direct-entity-identifier-match")]
public class VesselDecisionTests
{
    private const string OtherShip = "船舶 IMO 號碼相同，但名單 DJ:9另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核";
    private static readonly SourceProfile Listed = Ship(ImoNumber(Imo));
    private static readonly ScreenedSubject Registered = Vessel(taxId: Number);

    private static SourceProfile Typed(string recordType) => Listed with { RecordType = recordType };

    public static TheoryData<string, ScreenedSubject, SourceProfile, string, string?> Ships { get; } = new()
    {
        { "flag on one side only", Vessel(), Ship(ImoNumber("IMO 9123453")), Matched, null },
        { "IMO prefix on one side only", Vessel(), Listed, Matched, null },
        { "written with separators", Vessel("IMO 912-3453"), Ship(ImoNumber("912.3453")), Matched, null },
        { "written twice on the profile", Vessel(), Ship(ImoNumber(Imo), ImoNumber("IMO 9123453")), Matched, null },
        { "names differ", Vessel(), Listed with { Names = [OtherFirm] }, Matched,
            $"船舶 IMO 號碼相同，但名稱不完全相同：受檢對象「{Firm}」；名單 DJ:9「{OtherFirm}」；依船舶 IMO 號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）" },
        { "the subject ship's name masked", Vessel() with { Names = ["鼎盛○○管理股份有限公司"] }, Listed with { Names = [OtherFirm] }, Matched, null },
        { "record type in full width", Vessel(), Typed("Ｖｅｓｓｅｌ "), Matched, null },
        { "an equal registration number too", Registered, Ship(Registration(Number), ImoNumber(Imo)), Matched, null },
        { "a registration number on one side only", Registered, Listed, Matched, null },
        { "an equal invalid registration number", Vessel(taxId: "53917463"), Ship(Registration("53917463"), ImoNumber(Imo)), Matched, null },
        { "another IMO number on the profile", Vessel(), Ship(ImoNumber("IMO 9234563"), ImoNumber("IMO 9123453")), Agreement, OtherShip },
        { "a different registration number", Registered, Ship(Registration(OtherNumber), ImoNumber("IMO " + Imo)), Agreement,
            "船舶 IMO 號碼相同，但雙方同一登記處（TW）的登記號碼不同，可能不是同一實體；未自動判定，請覆核" },
        { "another IMO number and a different registration number", Registered, Ship(Registration(OtherNumber), ImoNumber(Imo), ImoNumber("9234563")), Agreement, OtherShip },
        { "company profile carrying the ship's IMO number", Vessel(), Entity(ImoNumber(Imo)) with { Names = ["宏遠航運股份有限公司"] }, Agreement, null },
        { "operating company against the vessel record", Operator() with { TaxId = null }, Listed, Agreement, null },
        { "7 digits failing the check digit", Vessel("IMO9123456"), Ship(ImoNumber("9123456")), Agreement, null },
        { "6 digits", Vessel("IMO912345"), Ship(ImoNumber("912345")), Agreement, null },
        { "record type empty", Vessel(), Typed(""), Agreement, null },
        { "record type Unknown", Vessel(), Typed("Unknown"), Agreement, null },
        { "record type Non-Individual", Vessel(), Typed("Non-Individual"), Agreement, null },
        { "a different IMO number", Vessel(), Ship(ImoNumber("IMO 9234563")), Conflicting, null },
    };

    [Theory]
    [MemberData(nameof(Ships))]
    public void An_equal_valid_IMO_number_of_a_vessel_concludes_match_and_nothing_else_does(string pair, ScreenedSubject s, SourceProfile p, string codes, string? note)
    {
        var e = AssertDecided(s, p, codes).Evidence[EvidenceGroup.EntityIdentifier];
        Assert.Equal((pair, codes == Conflicting ? Conflict : Exact, note), (pair, e.Status, e.Note));
        if (codes != Conflicting) Assert.Equal(codes == Matched ? "SAME_IMO_NUMBER" : null, e.Detail);
    }

    public static TheoryData<ScreenedSubject, SourceProfile, string, ComparisonStatus?> NotCompared() => new()
    {
        { Vessel() with { PartyType = "個人" }, Listed, NonPerson, null },
        { Vessel(), Typed("Person "), PersonRecord, null },
        { Vessel(), Typed("Individual"), PersonRecord, null },
        { Vessel(), Ship(), NonPerson, ProfileMissing },
    };

    [Theory]
    [MemberData(nameof(NotCompared))]
    public void A_person_on_either_side_or_a_ship_without_a_number_is_not_compared(ScreenedSubject s, SourceProfile p, string codes, ComparisonStatus? status)
    {
        var e = AssertDecided(s, p, codes).Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        Assert.Equal((status, null), (e?.Status, e?.Note));
    }
}
