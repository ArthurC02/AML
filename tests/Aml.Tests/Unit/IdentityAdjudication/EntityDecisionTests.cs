using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(EntityDecision))]
public class EntityDecisionTests
{
    private const string Firm = "鼎盛資產管理股份有限公司";
    private const string Number = "53917462";
    private const string Match = "DIRECT_ENTITY_IDENTIFIER_MATCH,ENTITY_IDENTIFIER_AGREEMENT";
    private const string Agreement = "ENTITY_IDENTIFIER_AGREEMENT";
    private const string NonPerson = "NON_PERSON_SUBJECT_REVIEW";
    private const string Conflicting = "ENTITY_IDENTIFIER_CONFLICT";
    private const string NameAgreement = "ENTITY_NAME_AGREEMENT";
    private const int Row5 = Stage3Rows.PartialSupport;
    private static readonly Address Abroad = new("通訊位址", "1 Queen's Road Central, Hong Kong", null, "HK");

    [Theory]
    [InlineData(null, null)]
    [InlineData("TW", null)]
    [InlineData("Atlantis", null)]
    [InlineData(null, "AMBIGUOUS:國籍 1")]
    public void An_equal_valid_uniform_number_of_a_taiwan_record_concludes_match_whatever_the_nationality_and_addresses(string? nationality, string? finding)
    {
        var r = IdentityDecisionPolicy.Decide(Company(Number) with
        {
            Nationalities = nationality is null ? [] : [nationality],
            Findings = finding is null ? [] : [finding],
            Addresses = [Abroad],
        }, Entity(Registration(Number)));

        Assert.Equal((IdentityDecision.Match, (int?)null, Match), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Equal(Exact, r.Evidence[EvidenceGroup.EntityIdentifier].Status);
    }

    [Theory]
    [InlineData("HK", true)]
    [InlineData("HK", false)]
    [InlineData("HK,JP", true)]
    public void A_tax_number_of_a_subject_naming_another_country_never_compares_with_a_taiwan_record(string nationalities, bool equal)
    {
        var r = IdentityDecisionPolicy.Decide(Company(Number) with { Nationalities = nationalities.Split(',') }, Entity(Registration(equal ? Number : "24536817")));

        Assert.Equal((IdentityDecision.Review, (int?)Row5, NameAgreement), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Equal(Uncertain, r.Evidence[EvidenceGroup.EntityIdentifier].Status);
    }

    private const IdentityDecision Probable = IdentityDecision.ProbableMatch;
    private const int Row2 = Stage3Rows.UniqueIdentifier;

    private static Document Registration(string number, string? country = "TW", string label = "統一編號") =>
        new("REGISTRATION_NUMBER", number, country) { TypeAsWritten = label };

    private static ScreenedSubject Company(string? taxId) =>
        new(SubjectRole.Customer, null, [Firm], null, null, ["TW"], null, null,
            taxId is null ? null : new FieldValue(taxId, ValueState.Present), null, [], [], PartyType: "法人");

    private const string Imo = "9123453";

    private static Document ImoNumber(string number) => new("IMO_NUMBER", number);

    private const string SameImo = "SAME_IMO_NUMBER";
    private const string PersonRecord = "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER";

    private static ScreenedSubject Vessel(string number = "IMO" + Imo) => Company(null) with { Document = new("IMO_NUMBER", number, "PA"), PartyType = "船舶" };

    private static ScreenedSubject Operator() => Company(Number) with { Document = new("IMO_NUMBER", "IMO" + Imo, "PA") };

    private static SourceProfile Ship(params Document[] documents) => Entity(documents) with { RecordType = "Vessel" };

    private static SourceProfile Entity(params Document[] documents) =>
        new(ProfileKey.Of("DJ:9"), null, [Firm], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            documents, RecordType: "Entity");

    [Theory]
    [InlineData("equal number", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal number in full-width digits", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal number with a hyphen", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal number, 7th digit 7, valid by the total + 1", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal number, 7th digit 7, valid without the + 1", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal number, 7th digit 7, invalid with and without the + 1", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal number, 7th digit not 7, valid only by a + 1", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject nationality written 中華民國", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject nationalities TW and HK", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject nationality ambiguous beside HK", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("several IMO numbers on the profile, one equal", Probable, Row2, Agreement, Exact,
        "船舶 IMO 號碼相同，但名單 DJ:9另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核")]
    [InlineData("equal number, no pair of names the same", IdentityDecision.Match, null, Match, Exact,
        "登記號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」、「Dingsheng Asset Management Co.」；名單 DJ:9「宏遠投資股份有限公司」、「Hongyuan Investment Co.」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）")]
    [InlineData("equal number, one pair of several names the same", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject tax number TW beside a document of another country", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal 8 digits failing the check", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 7 digits", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal letters in another case", Probable, Row2, Agreement, Exact, null)]
    [InlineData("national ID in the tax field", Probable, Row2, Agreement, Exact, null)]
    [InlineData("profile holds a second number of the registry", Probable, Row2, Agreement, Exact,
        "登記號碼相同，但名單 DJ:9另載同一登記處（TW）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核")]
    [InlineData("subject holds a second number of the registry", Probable, Row2, Agreement, Exact,
        "登記號碼相同，但受檢對象另載同一登記處（TW）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核")]
    [InlineData("vessel record with an equal registration number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal valid IMO number of a vessel, flag on one side only", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("equal valid IMO number, IMO prefix on one side only", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("equal valid IMO number written with separators", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("equal valid IMO number written twice on the profile", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("equal valid IMO number, names differ", IdentityDecision.Match, null, Match, Exact,
        "船舶 IMO 號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」；名單 DJ:9「宏遠投資股份有限公司」；依船舶 IMO 號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）", SameImo)]
    [InlineData("equal valid IMO number, the subject ship's name masked", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("company profile carrying the ship's IMO number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("operating company against the vessel record", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 7-digit IMO number failing the check digit", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 6-digit IMO number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal valid IMO number, different registration number", Probable, Row2, Agreement, Exact,
        "船舶 IMO 號碼相同，但雙方同一登記處（TW）的登記號碼不同，可能不是同一實體；未自動判定，請覆核")]
    [InlineData("equal valid registration number, different IMO number", Probable, Row2, Agreement, Exact,
        "登記號碼相同，但雙方的船舶 IMO 號碼不同，可能不是同一實體；未自動判定，請覆核")]
    [InlineData("equal valid registration and IMO numbers, company on both sides", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal valid IMO number beside another IMO number and a different registration number", Probable, Row2, Agreement, Exact,
        "船舶 IMO 號碼相同，但名單 DJ:9另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核")]
    [InlineData("equal valid registration and IMO numbers, vessel on both sides", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("equal registration and IMO numbers, a competing IMO number last", Probable, Row2, Agreement, Exact,
        "船舶 IMO 號碼相同，但名單 DJ:9另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核")]
    [InlineData("equal registration and IMO numbers, a competing IMO number first", Probable, Row2, Agreement, Exact,
        "船舶 IMO 號碼相同，但名單 DJ:9另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核")]
    [InlineData("equal valid IMO number, registration number on one side only", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("equal invalid registration number, equal valid IMO number", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("natural-person subject, equal valid IMO number", IdentityDecision.Review, null, NonPerson, null, null)]
    [InlineData("record type Person with a trailing space", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type Individual", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type empty", Probable, Row2, Agreement, Exact, null)]
    [InlineData("record type Unknown", Probable, Row2, Agreement, Exact, null)]
    [InlineData("record type Non-Individual", Probable, Row2, Agreement, Exact, null)]
    [InlineData("vessel record type in full width", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("leading zeros", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null)]
    [InlineData("different number", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null)]
    [InlineData("different IMO number", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null)]
    [InlineData("equal values without a digit, so no key", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("equal number under another jurisdiction", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("equal number, profile without a jurisdiction", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject country HK, equal 8 digits", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject country HK, equal number of HK", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject countries HK and JP, equal numbers of both", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("equal number, one of two equal pairs labelled a uniform number on both sides", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal 7 digits and a letter that would pass the check", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject IMO number against a profile registration number", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject without a number", IdentityDecision.Review, Row5, NameAgreement, SubjectMissing, null)]
    [InlineData("vessel profile without documents", IdentityDecision.Review, null, NonPerson, ProfileMissing, null)]
    [InlineData("natural-person subject, equal number", IdentityDecision.Review, null, NonPerson, null, null)]
    [InlineData("subject typed Natural Person (sole proprietor), equal number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("profile issuer written [TW] Taiwan", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("profile issuer written [TW] Japanese registry", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    public void An_equal_valid_registration_number_of_an_organisation_concludes_match_and_nothing_else_does(string cell, IdentityDecision decision, int? row,
        string codes, ComparisonStatus? identifier, string? note, string? detail = null)
    {
        var (s, p) = (Company(Number), Entity(Registration(Number)));
        (s, p) = cell switch
        {
            "equal number" => (s, p),
            "equal number in full-width digits" => (s, Entity(Registration("５３９１７４６２"))),
            "equal number with a hyphen" => (s, Entity(Registration("5391-7462"))),
            "equal number, 7th digit 7, valid by the total + 1" => (Company("10000073"), Entity(Registration("10000073"))),
            "equal number, 7th digit 7, valid without the + 1" => (Company("10000074"), Entity(Registration("10000074"))),
            "equal number, 7th digit 7, invalid with and without the + 1" => (Company("10000071"), Entity(Registration("10000071"))),
            "equal number, 7th digit not 7, valid only by a + 1" => (Company("53917466"), Entity(Registration("53917466"))),
            "subject nationality written 中華民國" => (s with { Nationalities = ["中華民國"] }, p),
            "subject nationalities TW and HK" => (s with { Nationalities = ["TW", "HK"] }, p),
            "subject nationality ambiguous beside HK" => (s with { Nationalities = ["HK"], Findings = [$"{Findings.Ambiguous}:國籍 2"] }, p),
            "several IMO numbers on the profile, one equal" => (Vessel(), Ship(ImoNumber("IMO 9234563"), ImoNumber("IMO 9123453"))),
            "equal number, no pair of names the same" => (s with { Names = [Firm, "Dingsheng Asset Management Co."] },
                p with { Names = ["宏遠投資股份有限公司", "Hongyuan Investment Co."] }),
            "equal number, one pair of several names the same" => (s with { Names = [Firm, "Dingsheng Asset Management Co."] },
                p with { Names = ["宏遠投資股份有限公司", Firm] }),
            "subject tax number TW beside a document of another country" => (s with { Document = Registration("24536817", "HK") }, p),
            "equal 8 digits failing the check" => (Company("53917463"), Entity(Registration("53917463"))),
            "equal 7 digits" => (Company("5391746"), Entity(Registration("5391746"))),
            "equal letters in another case" => (Company("ab123456"), Entity(Registration("AB123456"))),
            "national ID in the tax field" => (Company("A123456789"), Entity(Registration("A123456789"))),
            "profile holds a second number of the registry" => (s, Entity(Registration("86427531"), Registration(Number))),
            "subject holds a second number of the registry" => (s with { Document = Registration("24536817") }, p),
            "vessel record with an equal registration number" => (s, p with { RecordType = "Vessel" }),
            "equal valid IMO number of a vessel, flag on one side only" => (Vessel(), Ship(ImoNumber("IMO 9123453"))),
            "equal valid IMO number, IMO prefix on one side only" => (Vessel(), Ship(ImoNumber(Imo))),
            "equal valid IMO number written with separators" => (Vessel("IMO 912-3453"), Ship(ImoNumber("912.3453"))),
            "equal valid IMO number written twice on the profile" => (Vessel(), Ship(ImoNumber(Imo), ImoNumber("IMO 9123453"))),
            "equal valid IMO number, names differ" => (Vessel(), Ship(ImoNumber(Imo)) with { Names = ["宏遠投資股份有限公司"] }),
            "equal valid IMO number, the subject ship's name masked" => (Vessel() with { Names = ["鼎盛○○管理股份有限公司"] },
                Ship(ImoNumber(Imo)) with { Names = ["宏遠投資股份有限公司"] }),
            "company profile carrying the ship's IMO number" => (Vessel(), Entity(ImoNumber(Imo)) with { Names = ["宏遠航運股份有限公司"] }),
            "operating company against the vessel record" => (Operator() with { TaxId = null }, Ship(ImoNumber(Imo))),
            "equal 7-digit IMO number failing the check digit" => (Vessel("IMO9123456"), Ship(ImoNumber("9123456"))),
            "equal 6-digit IMO number" => (Vessel("IMO912345"), Ship(ImoNumber("912345"))),
            "equal valid IMO number, different registration number" => (Vessel() with { TaxId = new FieldValue(Number, ValueState.Present) },
                Ship(Registration("86427531"), ImoNumber("IMO " + Imo))),
            "equal valid registration number, different IMO number" => (Operator(), Entity(Registration(Number), ImoNumber("IMO 9234563"))),
            "equal valid IMO number beside another IMO number and a different registration number" => (Vessel() with { TaxId = new FieldValue(Number, ValueState.Present) },
                Ship(Registration("86427531"), ImoNumber(Imo), ImoNumber("9234563"))),
            "equal valid registration and IMO numbers, company on both sides" => (Operator(), Entity(Registration(Number), ImoNumber(Imo))),
            "equal valid registration and IMO numbers, vessel on both sides" => (Vessel() with { TaxId = new FieldValue(Number, ValueState.Present) },
                Ship(Registration(Number), ImoNumber(Imo))),
            "equal registration and IMO numbers, a competing IMO number last" => (Operator(),
                Entity(Registration(Number), ImoNumber(Imo), ImoNumber("9234563"))),
            "equal registration and IMO numbers, a competing IMO number first" => (Operator(),
                Entity(ImoNumber("9234563"), ImoNumber(Imo), Registration(Number))),
            "equal valid IMO number, registration number on one side only" => (Vessel() with { TaxId = new FieldValue(Number, ValueState.Present) }, Ship(ImoNumber(Imo))),
            "equal invalid registration number, equal valid IMO number" => (Vessel() with { TaxId = new FieldValue("53917463", ValueState.Present) },
                Ship(Registration("53917463"), ImoNumber(Imo))),
            "natural-person subject, equal valid IMO number" => (Vessel() with { PartyType = "個人" }, Ship(ImoNumber(Imo))),
            "record type Person with a trailing space" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Person " }),
            "record type Individual" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Individual" }),
            "record type empty" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "" }),
            "record type Unknown" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Unknown" }),
            "record type Non-Individual" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Non-Individual" }),
            "vessel record type in full width" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Ｖｅｓｓｅｌ " }),
            "leading zeros" => (Company("0053917462"), p),
            "different number" => (s, Entity(Registration("86427531"))),
            "different IMO number" => (Vessel(), Ship(ImoNumber("IMO 9234563"))),
            "equal values without a digit, so no key" => (Company("UNREGISTERED"), Entity(Registration("Unregistered"))),
            "equal number under another jurisdiction" => (s, Entity(Registration(Number, "HK"))),
            "equal number, profile without a jurisdiction" => (s, Entity(Registration(Number, null))),
            "subject country HK, equal 8 digits" => (s with { Nationalities = ["HK"] }, p),
            "subject country HK, equal number of HK" => (s with { Nationalities = ["HK"] }, Entity(Registration(Number, "HK"))),
            "subject countries HK and JP, equal numbers of both" => (s with { Nationalities = ["HK", "JP"] }, Entity(Registration(Number, "HK"), Registration(Number, "JP"))),
            "equal number, one of two equal pairs labelled a uniform number on both sides" => (s with { Document = Registration(Number, label: "公司登記") }, p),
            "equal 7 digits and a letter that would pass the check" => (Company("5391746D"), Entity(Registration("5391746D"))),
            "subject IMO number against a profile registration number" => (Vessel(), p),
            "subject without a number" => (Company(null), p),
            "vessel profile without documents" => (Vessel(), Ship()),
            "natural-person subject, equal number" => (s with { PartyType = "個人" }, p),
            "subject typed Natural Person (sole proprietor), equal number" => (s with { PartyType = "Natural Person (sole proprietor)" }, p),
            "profile issuer written [TW] Taiwan" => (s, Entity(Registration(Number, "[TW] Taiwan"))),
            "profile issuer written [TW] Japanese registry" => (s, Entity(Registration(Number, "[TW] Japanese registry"))),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };

        var r = IdentityDecisionPolicy.Decide(s, p);
        var e = r.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        Assert.Equal((decision, row, codes), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Equal((identifier, note), (e?.Status, e?.Note));
        if (identifier == Exact) Assert.Equal(detail, e!.Detail);
    }

    [Theory]
    [InlineData("none", "full", IdentityDecision.Review, Stage3Rows.PartialSupport, "ENTITY_NAME_AGREEMENT", Exact, "ORG_NAME_FULL", null)]
    [InlineData("none", "stem", IdentityDecision.Review, Stage3Rows.PartialSupport, "ENTITY_NAME_AGREEMENT", Partial, "ORG_NAME_STEM", null)]
    [InlineData("none", "latin stem", IdentityDecision.Review, Stage3Rows.PartialSupport, "ENTITY_NAME_AGREEMENT", Partial, "ORG_NAME_STEM", null)]
    [InlineData("none", "stem of one of several forms", IdentityDecision.Review, Stage3Rows.PartialSupport, "ENTITY_NAME_AGREEMENT", Partial, "ORG_NAME_STEM", null)]
    [InlineData("none", "short stem", IdentityDecision.Review, null, "ENTITY_NAME_AGREEMENT", Partial, "ORG_NAME_STEM_SHORT", null)]
    [InlineData("none", "different", IdentityDecision.Review, null, NonPerson, Conflict, null, null)]
    [InlineData("none", "latin form against a chinese form", IdentityDecision.Review, null, NonPerson, Uncertain, "NOT_COMPARABLE_CROSS_SCRIPT", null)]
    [InlineData("none", "chinese form against a latin form", IdentityDecision.Review, null, NonPerson, Uncertain, "NOT_COMPARABLE_CROSS_SCRIPT", null)]
    [InlineData("none", "masked profile name", IdentityDecision.Review, null, NonPerson, ProfileMissing, null, null)]
    [InlineData("none", "masked subject name", IdentityDecision.Review, null, NonPerson, SubjectMissing, null, null)]
    [InlineData("none", "senior manager and the same name", IdentityDecision.Review, Stage3Rows.PartialSupport, "ENTITY_SENIOR_MANAGER_AGREEMENT", Exact, "ORG_NAME_FULL", null)]
    [InlineData("none", "vessel record, same name", IdentityDecision.Review, null, NonPerson, Exact, null, null)]
    [InlineData("none", "natural-person subject, same name", IdentityDecision.Review, null, NonPerson, Exact, null, null)]
    [InlineData("none", "person record, same name", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, Exact, null, null)]
    [InlineData("equal valid", "full", IdentityDecision.Match, null, Match, Exact, "ORG_NAME_FULL", null)]
    [InlineData("equal valid", "stem", IdentityDecision.Match, null, Match, Partial, "ORG_NAME_STEM",
        "登記號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」；名單 DJ:9「鼎盛資產管理有限公司」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）")]
    [InlineData("equal valid", "short stem", IdentityDecision.Match, null, Match, Partial, "ORG_NAME_STEM_SHORT",
        "登記號碼相同，但名稱不完全相同：受檢對象「鼎盛有限公司」；名單 DJ:9「鼎盛股份有限公司」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）")]
    [InlineData("equal valid", "different", IdentityDecision.Match, null, Match, Conflict, null,
        "登記號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」；名單 DJ:9「宏遠投資股份有限公司」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）")]
    [InlineData("equal valid", "latin form against a chinese form", IdentityDecision.Match, null, Match, Uncertain, "NOT_COMPARABLE_CROSS_SCRIPT", null)]
    [InlineData("equal invalid", "full", Probable, Row2, Agreement, Exact, "ORG_NAME_FULL", null)]
    [InlineData("equal invalid", "different", Probable, Row2, Agreement, Conflict, null, null)]
    [InlineData("different", "full", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Exact, "ORG_NAME_FULL", null)]
    [InlineData("different", "different", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null, null)]
    public void A_vendor_organisation_is_compared_by_its_organisation_name_and_a_name_alone_concludes_nothing(string identifier, string names,
        IdentityDecision decision, int? row, string codes, ComparisonStatus nameStatus, string? nameDetail, string? note)
    {
        var s = identifier switch
        {
            "none" => Company(null),
            "equal valid" => Company(Number),
            "equal invalid" => Company("53917463"),
            "different" => Company(Number),
            _ => throw new ArgumentOutOfRangeException(nameof(identifier), identifier, null),
        };
        var p = identifier switch
        {
            "none" => Entity(),
            "equal valid" => Entity(Registration(Number)),
            "equal invalid" => Entity(Registration("53917463")),
            _ => Entity(Registration("86427531")),
        };
        (s, p) = names switch
        {
            "full" => (s, p),
            "stem" => (s, p with { Names = ["鼎盛資產管理有限公司"] }),
            "latin stem" => (s with { Names = ["Dingsheng Asset Management Co., Ltd."] }, p with { Names = ["DINGSHENG ASSET MANAGEMENT LTD"] }),
            "stem of one of several forms" => (s with { Names = [Firm, "Dingsheng Asset Management Co., Ltd."] }, p with { Names = ["宏遠投資股份有限公司", "Dingsheng Asset Management Ltd"] }),
            "short stem" => (s with { Names = ["鼎盛有限公司"] }, p with { Names = ["鼎盛股份有限公司"] }),
            "different" => (s, p with { Names = ["宏遠投資股份有限公司"] }),
            "latin form against a chinese form" => (s, p with { Names = ["Dingsheng Asset Management Co., Ltd."] }),
            "chinese form against a latin form" => (s with { Names = ["Dingsheng Asset Management Co., Ltd."] }, p),
            "masked profile name" => (s, p with { Names = ["鼎盛○○管理股份有限公司"] }),
            "masked subject name" => (s with { Names = ["鼎盛○○管理股份有限公司"] }, p),
            "senior manager and the same name" => (s with { Relatives = [new Relative("王大明", "負責人")] }, p with { Relationships = [new ProfileRelationship(new("1"), "王大明", "Director")] }),
            "vessel record, same name" => (s, p with { RecordType = "Vessel" }),
            "natural-person subject, same name" => (s with { PartyType = "個人" }, p),
            "person record, same name" => (s, p with { RecordType = "Person" }),
            _ => throw new ArgumentOutOfRangeException(nameof(names), names, null),
        };

        var r = IdentityDecisionPolicy.Decide(s, p);

        Assert.Equal((decision, row, codes), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        var name = r.Evidence[EvidenceGroup.Name];
        Assert.Equal((nameStatus, nameDetail), (name.Status, name.Detail));
        Assert.Equal(p.RecordType == "Entity" && s.PartyType == "法人", name.OrganisationNames is not null);
        Assert.Equal(note, r.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Note);
    }

    [Theory]
    [InlineData("profile", "統一編號", IdentityDecision.Match, Match)]
    [InlineData("profile", "營利事業統一編號", IdentityDecision.Match, Match)]
    [InlineData("profile", "公司統一編號", IdentityDecision.Match, Match)]
    [InlineData("profile", "公司登記", Probable, Agreement)]
    [InlineData("profile", "商業登記", Probable, Agreement)]
    [InlineData("profile", "Registration Number", Probable, Agreement)]
    [InlineData("profile", "Company Registration", Probable, Agreement)]
    [InlineData("profile", "Company Registration Number", Probable, Agreement)]
    [InlineData("profile", "Company Identification Number", Probable, Agreement)]
    [InlineData("subject", "營利事業統一編號", IdentityDecision.Match, Match)]
    [InlineData("subject", "公司登記", Probable, Agreement)]
    public void A_taiwan_number_concludes_only_labelled_a_uniform_number_on_both_sides(string side, string label, IdentityDecision decision, string codes)
    {
        var (s, p) = side == "profile"
            ? (Company(Number), Entity(Registration(Number, label: label)))
            : (Company(null) with { Document = Registration(Number, label: label) }, Entity(Registration(Number)));

        var r = IdentityDecisionPolicy.Decide(s, p);

        Assert.Equal((decision, codes), (r.Decision, string.Join(",", r.ReasonCodes)));
    }
}
