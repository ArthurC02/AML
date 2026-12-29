using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Tests.EntityInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(EntityDecision), Rule = "identity-rules.md#direct-entity-identifier-match")]
public class EntityDecisionTests
{
    private const string Renamed = "；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）";
    private const string OtherShip = "名單 DJ:9另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核";
    private const string Latin = "Dingsheng Asset Management Co., Ltd.";
    private const string Masked = "鼎盛○○管理股份有限公司";

    private static readonly ScreenedSubject S = Company(Number);
    private static readonly SourceProfile P = Entity(Registration(Number));
    private static readonly ScreenedSubject TwoNames = S with { Names = [Firm, "Dingsheng Asset Management Co."] };

    private static (string, ScreenedSubject, SourceProfile, string, string?) Both(string pair, string number, string codes) => (pair, Company(number), Entity(Registration(number)), codes, null);

    private static readonly (string, ScreenedSubject, SourceProfile, string, string?)[] EqualNumbers =
    [
        ("equal number", S, P, Matched, null),
        ("full-width digits", S, Entity(Registration("５３９１７４６２")), Matched, null),
        ("a hyphen", S, Entity(Registration("5391-7462")), Matched, null),
        Both("7th digit 7, valid by the total + 1", "10000073", Matched),
        Both("7th digit 7, valid without the + 1", "10000074", Matched),
        Both("7th digit 7, invalid with and without the + 1", "10000071", Agreement),
        Both("7th digit not 7, valid only by a + 1", "53917466", Agreement),
        Both("8 digits failing the check", "53917463", Agreement),
        Both("7 digits", "5391746", Agreement),
        Both("7 digits and a letter that would pass the check", "5391746D", Agreement),
        Both("national ID in the tax field", "A123456789", Agreement),
        ("letters in another case", Company("ab123456"), Entity(Registration("AB123456")), Agreement, null),
        ("no pair of names the same", TwoNames, P with { Names = [OtherFirm, "Hongyuan Investment Co."] }, Matched,
            $"登記號碼相同，但名稱不完全相同：受檢對象「{Firm}」、「Dingsheng Asset Management Co.」；名單 DJ:9「{OtherFirm}」、「Hongyuan Investment Co.」{Renamed}"),
        ("one pair of several names the same", TwoNames, P with { Names = [OtherFirm, Firm] }, Matched, null),
        ("profile holds a second number of the registry", S, Entity(Registration(OtherNumber), Registration(Number)), Agreement,
            "登記號碼相同，但名單 DJ:9另載同一登記處（TW）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核"),
        ("subject holds a second number of the registry", S with { Identification = Registration("24536817") }, P, Agreement,
            "登記號碼相同，但受檢對象另載同一登記處（TW）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核"),
        ("one of two equal pairs labelled a uniform number on both sides", S with { Identification = Registration(Number, label: "公司登記") }, P, Matched, null),
        ("vessel record with an equal registration number", S, P with { RecordType = "Vessel" }, Agreement, null),
        ("subject typed Natural Person (sole proprietor)", S with { PartyType = "Natural Person (sole proprietor)" }, P, Agreement, null),
        ("a different IMO number", Operator(), Entity(Registration(Number), ImoNumber("IMO 9234563")), Agreement,
            "登記號碼相同，但雙方的船舶 IMO 號碼不同，可能不是同一實體；未自動判定，請覆核"),
        ("an equal IMO number, company on both sides", Operator(), Entity(Registration(Number), ImoNumber(Imo)), Matched, null),
        ("a competing IMO number last", Operator(), Entity(Registration(Number), ImoNumber(Imo), ImoNumber("9234563")), Agreement, "船舶 IMO 號碼相同，但" + OtherShip),
        ("a competing IMO number first", Operator(), Entity(ImoNumber("9234563"), ImoNumber(Imo), Registration(Number)), Agreement, "船舶 IMO 號碼相同，但" + OtherShip),
    ];

    private static (string, ScreenedSubject, SourceProfile, string, string?)[] Jurisdictions() =>
    [
        ("subject nationality written 中華民國", S with { Nationalities = ["中華民國"] }, P, Matched, null),
        ("subject nationalities TW and HK", S with { Nationalities = ["TW", "HK"] }, P, Matched, null),
        ("subject tax number TW beside a document of another country", S with { Identification = Registration("24536817", "HK") }, P, Matched, null),
        ("subject country HK, equal number of HK", S with { Nationalities = ["HK"] }, Entity(Registration(Number, "HK")), Agreement, null),
        ("profile issuer written [TW] Taiwan", S, Entity(Registration(Number, "[TW] Taiwan")), Matched, null),
    ];

    private static (string, ScreenedSubject, SourceProfile, string, string?)[] DifferentNumbers() =>
    [
        ("leading zeros", Company("0053917462"), P, Conflicting, null),
        ("different number", S, Entity(Registration(OtherNumber)), Conflicting, null),
    ];

    public static TheoryData<string, ScreenedSubject, SourceProfile, string, string?> Compared() => [.. EqualNumbers, .. Jurisdictions(), .. DifferentNumbers()];

    [Theory]
    [MemberData(nameof(Compared))]
    public void An_equal_valid_registration_number_of_an_organisation_concludes_match_and_nothing_else_does(string pair, ScreenedSubject s, SourceProfile p, string codes, string? note)
    {
        var e = AssertDecided(s, p, codes).Evidence[EvidenceGroup.EntityIdentifier];
        Assert.Equal((pair, codes == Conflicting ? Conflict : Exact, note, null), (pair, e.Status, e.Note, codes == Conflicting ? null : e.Detail));
    }

    public static TheoryData<string, ScreenedSubject, SourceProfile, string, ComparisonStatus?> NotCompared() => new()
    {
        { "subject nationality ambiguous beside HK", S with { Nationalities = ["HK"], Findings = [Finding.Of(Findings.Ambiguous, "國籍 2")] }, P, NameAgreement, Uncertain },
        { "subject country HK, equal 8 digits", S with { Nationalities = ["HK"] }, P, NameAgreement, Uncertain },
        { "subject country HK, another number", S with { Nationalities = ["HK"] }, Entity(Registration("24536817")), NameAgreement, Uncertain },
        { "subject countries HK and JP, equal 8 digits of TW", S with { Nationalities = ["HK", "JP"] }, P, NameAgreement, Uncertain },
        { "subject countries HK and JP, equal numbers of both", S with { Nationalities = ["HK", "JP"] }, Entity(Registration(Number, "HK"), Registration(Number, "JP")), NameAgreement, Uncertain },
        { "equal number under another jurisdiction", S, Entity(Registration(Number, "HK")), NameAgreement, Uncertain },
        { "equal number, profile without a jurisdiction", S, Entity(Registration(Number, null)), NameAgreement, Uncertain },
        { "profile issuer written [TW] Japanese registry", S, Entity(Registration(Number, "[TW] Japanese registry")), NameAgreement, Uncertain },
        { "equal values without a digit, so no key", Company("UNREGISTERED"), Entity(Registration("Unregistered")), NameAgreement, Uncertain },
        { "subject IMO number against a profile registration number", Vessel(), P, NameAgreement, Uncertain },
        { "subject without a number", Company(null), P, NameAgreement, SubjectMissing },
        { "natural-person subject, equal number", S with { PartyType = "個人" }, P, NonPerson, null },
    };

    [Theory]
    [MemberData(nameof(NotCompared))]
    public void A_number_of_another_registry_or_party_is_not_compared(string pair, ScreenedSubject s, SourceProfile p, string codes, ComparisonStatus? status)
    {
        var e = AssertDecided(s, p, codes).Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        Assert.Equal((pair, status, null), (pair, e?.Status, e?.Note));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("TW", null)]
    [InlineData("Atlantis", null)]
    [InlineData(null, "AMBIGUOUS:國籍 1")]
    public void An_equal_valid_uniform_number_concludes_match_whatever_the_nationality_and_addresses(string? nationality, string? finding)
    {
        Address abroad = new("通訊位址", "1 Queen's Road Central, Hong Kong", null, "HK");
        var s = S with { Nationalities = nationality is null ? [] : [nationality], Findings = finding is null ? [] : Found.Of(finding), Addresses = [abroad] };
        Assert.Equal(Exact, AssertDecided(s, P, Matched).Evidence[EvidenceGroup.EntityIdentifier].Status);
    }

    [Theory]
    [InlineData("統一編號", Matched)]
    [InlineData("營利事業統一編號", Matched)]
    [InlineData("公司統一編號", Matched)]
    [InlineData("公司登記", Agreement)]
    [InlineData("商業登記", Agreement)]
    [InlineData("Registration Number", Agreement)]
    [InlineData("Company Registration", Agreement)]
    [InlineData("Company Registration Number", Agreement)]
    [InlineData("Company Identification Number", Agreement)]
    public void A_taiwan_number_concludes_only_labelled_a_uniform_number_on_both_sides(string label, string codes)
    {
        AssertDecided(S, Entity(Registration(Number, label: label)), codes);
        AssertDecided(Company(null) with { Identification = Registration(Number, label: label) }, P, codes);
    }

    private static string DifferentName(string own, string listed) => $"登記號碼相同，但名稱不完全相同：受檢對象「{own}」；名單 DJ:9「{listed}」{Renamed}";

    private static readonly ScreenedSubject Unnumbered = Company(null), Invalid = Company("53917463");
    private static readonly SourceProfile ListedUnnumbered = Entity(), ListedInvalid = Entity(Registration("53917463")), ListedOther = Entity(Registration(OtherNumber));

    public static TheoryData<string, ScreenedSubject, SourceProfile, string, ComparisonStatus, string?, string?> NamePairs { get; } = new()
    {
        { "full", Unnumbered, ListedUnnumbered, NameAgreement, Exact, "ORG_NAME_FULL", null },
        { "stem", Unnumbered, ListedUnnumbered with { Names = ["鼎盛資產管理有限公司"] }, NameAgreement, Partial, "ORG_NAME_STEM", null },
        { "latin stem", Unnumbered with { Names = [Latin] }, ListedUnnumbered with { Names = ["DINGSHENG ASSET MANAGEMENT LTD"] }, NameAgreement, Partial, "ORG_NAME_STEM", null },
        { "stem of one of several forms", Unnumbered with { Names = [Firm, Latin] }, ListedUnnumbered with { Names = [OtherFirm, "Dingsheng Asset Management Ltd"] }, NameAgreement, Partial, "ORG_NAME_STEM", null },
        { "different", Unnumbered, ListedUnnumbered with { Names = [OtherFirm] }, NonPerson, Conflict, null, null },
        { "latin form against a chinese form", Unnumbered, ListedUnnumbered with { Names = [Latin] }, NonPerson, Uncertain, "NOT_COMPARABLE_CROSS_SCRIPT", null },
        { "chinese form against a latin form", Unnumbered with { Names = [Latin] }, ListedUnnumbered, NonPerson, Uncertain, "NOT_COMPARABLE_CROSS_SCRIPT", null },
        { "masked profile name", Unnumbered, ListedUnnumbered with { Names = [Masked] }, NonPerson, ProfileMissing, null, null },
        { "masked subject name", Unnumbered with { Names = [Masked] }, ListedUnnumbered, NonPerson, SubjectMissing, null, null },
        { "senior manager and the same name", Unnumbered with { Relatives = [new("王大明", "負責人")] }, ListedUnnumbered with { Relationships = [new(new("1"), "王大明", "Director")] }, "ENTITY_SENIOR_MANAGER_AGREEMENT", Exact, "ORG_NAME_FULL", null },
        { "vessel record", Unnumbered, ListedUnnumbered with { RecordType = "Vessel" }, NonPerson, Exact, null, null },
        { "natural-person subject", Unnumbered with { PartyType = "個人" }, ListedUnnumbered, NonPerson, Exact, null, null },
        { "person record", Unnumbered, ListedUnnumbered with { RecordType = "Person" }, PersonRecord, Exact, null, null },
        { "equal valid number, full", S, P, Matched, Exact, "ORG_NAME_FULL", null },
        { "equal valid number, stem", S, P with { Names = ["鼎盛資產管理有限公司"] }, Matched, Partial, "ORG_NAME_STEM", DifferentName(Firm, "鼎盛資產管理有限公司") },
        { "equal valid number, short stem", S with { Names = ["鼎盛有限公司"] }, P with { Names = ["鼎盛股份有限公司"] }, Matched, Partial, "ORG_NAME_STEM_SHORT", DifferentName("鼎盛有限公司", "鼎盛股份有限公司") },
        { "equal valid number, different", S, P with { Names = [OtherFirm] }, Matched, Conflict, null, DifferentName(Firm, OtherFirm) },
        { "equal valid number, two scripts", S, P with { Names = [Latin] }, Matched, Uncertain, "NOT_COMPARABLE_CROSS_SCRIPT", null },
        { "equal invalid number, full", Invalid, ListedInvalid, Agreement, Exact, "ORG_NAME_FULL", null },
        { "equal invalid number, different", Invalid, ListedInvalid with { Names = [OtherFirm] }, Agreement, Conflict, null, null },
        { "different number, full", S, ListedOther, Conflicting, Exact, "ORG_NAME_FULL", null },
        { "different number, different", S, ListedOther with { Names = [OtherFirm] }, Conflicting, Conflict, null, null },
    };

    [Theory]
    [MemberData(nameof(NamePairs))]
    public void A_vendor_organisation_is_compared_by_its_organisation_name_and_a_name_alone_concludes_nothing(string pair, ScreenedSubject s, SourceProfile p, string codes, ComparisonStatus status, string? detail, string? note)
    {
        var r = AssertDecided(s, p, codes);
        var name = r.Evidence[EvidenceGroup.Name];
        Assert.Equal((pair, status, detail, note), (pair, name.Status, name.Detail, r.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Note));
        Assert.Equal(p.RecordType == "Entity" && s.PartyType == "法人", name.OrganisationNames is not null);
    }

    [Fact]
    public void A_short_stem_alone_is_named_without_a_row()
    {
        var r = IdentityDecisionPolicy.Decide(Company(null) with { Names = ["鼎盛有限公司"] }, Entity() with { Names = ["鼎盛股份有限公司"] });
        Assert.Equal((IdentityDecision.Review, null, Partial, "ORG_NAME_STEM_SHORT"), (r.Decision, r.Stage3Row, r.Evidence[EvidenceGroup.Name].Status, r.Evidence[EvidenceGroup.Name].Detail));
        Assert.Equal([NameAgreement], r.ReasonCodes);
    }
}
