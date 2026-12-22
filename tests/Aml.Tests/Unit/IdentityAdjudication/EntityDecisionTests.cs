using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.LegalPersons;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// The entity decision (identity-adjudication.md#direct-entity-identifier-match): a legal person's registration number equal
/// to an organisation record's concludes MATCH (user, 2026-12-08: 「法人統一編號完全相同就是MATCH」), whatever the names, within
/// limits that are the requester's, not a user ruling (a valid number of its jurisdiction, no other number of the registry on a side, an
/// organisation record); so does a ship's equal IMO number (user, 2026-12-08: 「可以，他就是id」) on any non-person record,
/// within the same limits by analogy (a valid IMO number, no other IMO number on a side); a different number of the other kind
/// on the two sides keeps either from concluding. Every other equal pair stays PROBABLE_MATCH. Invented firm 鼎盛資產管理股份有限公司.
/// The IMO check by hand (d1×7 + d2×6 + d3×5 + d4×4 + d5×3 + d6×2, valid when its last digit is d7):
/// 9123453: 63 + 6 + 10 + 12 + 12 + 10 = 113, valid. 9234563: 63 + 12 + 15 + 16 + 15 + 12 = 133, valid. 9123456: 113, last
/// digit 6, invalid.
/// The 統一編號 check by hand (weights 1,2,1,2,1,2,4,1, each product's digits summed, valid when divisible by 5, or with a
/// 7th digit 7 when the total + 1 is):
/// 53917462: 5,6,9,2,7,8,24→6,2 = 45, valid. 53917463: 46, invalid. 53917466: 5,6,9,2,7,8,24→6,6 = 49, 7th digit 6, so the
/// + 1 (50) does not apply: invalid. 10000073: 1,0,0,0,0,0,28→10,3 = 14, 7th digit 7, 15 valid. 10000074: 1 + 10 + 4 = 15,
/// valid without the + 1. 10000071: 1 + 10 + 1 = 12, + 1 = 13, invalid. 24536817 (a second number): 2,8,5,6,6,16→7,4,7 = 45, valid.
/// The explanation and the Case view: Unit/Cases/EntityDecisionCaseTests.
/// </summary>
[Unit(typeof(IdentityDecisionPolicy), typeof(EntityDecision))]
public class EntityDecisionTests
{
    private const string Firm = "鼎盛資產管理股份有限公司";
    private const string Number = "53917462";
    private const string Match = "DIRECT_ENTITY_IDENTIFIER_MATCH,ENTITY_IDENTIFIER_AGREEMENT";
    private const string Agreement = "ENTITY_IDENTIFIER_AGREEMENT";
    private const string NonPerson = "NON_PERSON_SUBJECT_REVIEW";
    private const string Conflicting = "ENTITY_IDENTIFIER_CONFLICT";
    // No identifier compares, the same firm name on both sides (identity-adjudication.md#organisation-name-comparison).
    private const string NameAgreement = "ENTITY_NAME_AGREEMENT";
    private const int Row5 = Stage3Rows.PartialSupport;
    private static readonly Address InTaiwan = new("永久地址", "臺北市中山區光明路220號", "臺北市中山區光明路220號", "TW");
    private static readonly Address Abroad = new("通訊位址", "1 Queen's Road Central, Hong Kong", null, "HK");

    // An ambiguous nationality: by R1 the same as none given (identity-rules.md#missing-ambiguous-and-real-values).
    private static ScreenedSubject Unreadable(ScreenedSubject s) => s with { Nationalities = [], Findings = [$"{Findings.Ambiguous}:國籍 1"] };

    public enum Nationality { Empty, Taiwan, HongKong, HongKongAndJapan, Placeholder, Ambiguous, Unrecognised, AmbiguousBesideHongKong }

    public enum Addressed { None, Taiwan, Abroad }

    private static (string[] Nationalities, string[] Findings) Written(Nationality nationality) => nationality switch
    {
        Nationality.Empty => (Array.Empty<string>(), Array.Empty<string>()),
        Nationality.Taiwan => (["TW"], []),
        Nationality.HongKong => (["HK"], []),
        Nationality.HongKongAndJapan => (["HK", "JP"], []),
        Nationality.Placeholder => ([], ["PLACEHOLDER_TEXT:國籍 1"]),
        Nationality.Ambiguous => ([], [$"{Findings.Ambiguous}:國籍 1"]),
        Nationality.AmbiguousBesideHongKong => (["HK"], [$"{Findings.Ambiguous}:國籍 2"]),
        _ => (["Atlantis"], []),
    };

    // A legal person's uniform number decides directly (user, 2026-12-21), its nationality Taiwan or not filled in (empty, or no
    // value read as a country): the addresses never change the MATCH on a Taiwan record.
    [Theory]
    [InlineData(Nationality.Empty, Addressed.None)]
    [InlineData(Nationality.Empty, Addressed.Taiwan)]
    [InlineData(Nationality.Empty, Addressed.Abroad)]
    [InlineData(Nationality.Taiwan, Addressed.None)]
    [InlineData(Nationality.Taiwan, Addressed.Taiwan)]
    [InlineData(Nationality.Taiwan, Addressed.Abroad)]
    [InlineData(Nationality.Placeholder, Addressed.None)]
    [InlineData(Nationality.Placeholder, Addressed.Taiwan)]
    [InlineData(Nationality.Placeholder, Addressed.Abroad)]
    [InlineData(Nationality.Ambiguous, Addressed.None)]
    [InlineData(Nationality.Ambiguous, Addressed.Taiwan)]
    [InlineData(Nationality.Ambiguous, Addressed.Abroad)]
    [InlineData(Nationality.Unrecognised, Addressed.None)]
    [InlineData(Nationality.Unrecognised, Addressed.Taiwan)]
    [InlineData(Nationality.Unrecognised, Addressed.Abroad)]
    public void An_equal_valid_uniform_number_of_a_taiwan_record_concludes_match_whatever_the_nationality_and_addresses(Nationality nationality, Addressed addressed)
    {
        var (nationalities, findings) = Written(nationality);
        Address[] addresses = addressed switch { Addressed.None => [], Addressed.Taiwan => [InTaiwan], _ => [Abroad] };
        var r = IdentityDecisionPolicy.Decide(Company(Number) with { Nationalities = nationalities, Findings = findings, Addresses = addresses }, Entity(Registration(Number)));

        Assert.Equal((IdentityDecision.Match, (int?)null, Match), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Equal(Exact, r.Evidence[EvidenceGroup.EntityIdentifier].Status);
    }

    // A nationality naming another country is filled in: the tax field is that registry's, so it never compares with a Taiwan
    // record, equal or different (the Claude session's reading, 2026-12-21): REVIEW on the firm names as before the rulings.
    [Theory]
    [InlineData(Nationality.HongKong, true)]
    [InlineData(Nationality.HongKong, false)]
    [InlineData(Nationality.HongKongAndJapan, true)]
    [InlineData(Nationality.HongKongAndJapan, false)]
    [InlineData(Nationality.AmbiguousBesideHongKong, true)]
    [InlineData(Nationality.AmbiguousBesideHongKong, false)]
    public void A_tax_number_of_a_subject_naming_another_country_never_compares_with_a_taiwan_record(Nationality nationality, bool equal)
    {
        var (nationalities, findings) = Written(nationality);
        var r = IdentityDecisionPolicy.Decide(Company(Number) with { Nationalities = nationalities, Findings = findings }, Entity(Registration(equal ? Number : "24536817")));

        Assert.Equal((IdentityDecision.Review, (int?)Row5, NameAgreement), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Equal(Uncertain, r.Evidence[EvidenceGroup.EntityIdentifier].Status);
    }
    private const IdentityDecision Probable = IdentityDecision.ProbableMatch;
    private const int Row2 = Stage3Rows.UniqueIdentifier;

    // A registration number as the readers give it: labelled with the source's 證件種類 (a uniform number unless a row says otherwise).
    private static Document Registration(string number, string? country = "TW", string label = "統一編號") =>
        new("REGISTRATION_NUMBER", number, country) { TypeAsWritten = label };

    private static ScreenedSubject Company(string? taxId) =>
        new(SubjectRole.Customer, null, [Firm], null, null, ["TW"], null, null,
            taxId is null ? null : new FieldValue(taxId, ValueState.Present), null, [], [], PartyType: "法人");

    private const string Imo = "9123453";

    private static Document ImoNumber(string number) => new("IMO_NUMBER", number);

    private const string SameImo = "SAME_IMO_NUMBER";
    private const string PersonRecord = "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER";

    // A subject that is itself a ship: its party type says so (船舶).
    private static ScreenedSubject Vessel(string number = "IMO" + Imo) => Company(null) with { Document = new("IMO_NUMBER", number, "PA"), PartyType = "船舶" };

    // A legal person (法人, not a ship) holding a ship's IMO number: the company that operates it.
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
    [InlineData("subject nationality written Taiwan", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject nationality written 中華民國", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject nationalities TW and HK", IdentityDecision.Match, null, Match, Exact, null)]
    // A nationality not read as a country is the field not filled in (user, 2026-12-21), so the tax field is Taiwan's as with
    // none given (identity-rules.md#direct-entity-identifier-match): each exclusion gives what it gives with a Taiwan nationality;
    // beside a real other country (HK) the nationality is filled in and the Taiwan record is not compared.
    [InlineData("subject nationality given, not a country", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject nationality read as ambiguous", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject nationality placeholder text", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject nationality ambiguous, names differ", IdentityDecision.Match, null, Match, Exact,
        "登記號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」；名單 DJ:9「宏遠投資股份有限公司」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）")]
    [InlineData("subject nationality ambiguous, different number", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null)]
    [InlineData("subject nationality ambiguous, profile registered in HK", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject nationality ambiguous, profile without a country", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject nationality ambiguous, equal number failing the check", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject nationality ambiguous beside HK", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject nationality ambiguous, profile holds a second number of the registry", Probable, Row2, Agreement, Exact,
        "登記號碼相同，但名單 DJ:9另載同一登記處（TW）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核")]
    [InlineData("subject nationality ambiguous, vessel record", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject nationality ambiguous, sole proprietor", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject nationality ambiguous, generic label on the profile", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject nationality ambiguous, natural-person subject with a tax field", IdentityDecision.Review, null, NonPerson, null, null)]
    [InlineData("subject without a nationality, a finding on another field", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("several IMO numbers on the profile, one equal", Probable, Row2, Agreement, Exact,
        "船舶 IMO 號碼相同，但名單 DJ:9另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核")]
    [InlineData("equal number, no pair of names the same", IdentityDecision.Match, null, Match, Exact,
        "登記號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」、「Dingsheng Asset Management Co.」；名單 DJ:9「宏遠投資股份有限公司」、「Hongyuan Investment Co.」；依登記號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）")]
    [InlineData("equal number, one pair of several names the same", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("subject tax number TW beside a document of another country", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("equal 8 digits failing the check", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 7 digits", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 9 digits", Probable, Row2, Agreement, Exact, null)]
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
    [InlineData("vessel record type written in another case with spaces", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("equal valid IMO number, names differ", IdentityDecision.Match, null, Match, Exact,
        "船舶 IMO 號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」；名單 DJ:9「宏遠投資股份有限公司」；依船舶 IMO 號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構）", SameImo)]
    [InlineData("equal valid IMO number, the subject ship's name masked", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("company profile carrying the ship's IMO number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("aircraft profile carrying the ship's IMO number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("operating company against the vessel record", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 7-digit IMO number failing the check digit", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 6-digit IMO number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal 8-digit IMO number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("equal valid IMO number, different registration number", Probable, Row2, Agreement, Exact,
        "船舶 IMO 號碼相同，但雙方同一登記處（TW）的登記號碼不同，可能不是同一實體；未自動判定，請覆核")]
    [InlineData("equal valid registration number, different IMO number", Probable, Row2, Agreement, Exact,
        "登記號碼相同，但雙方的船舶 IMO 號碼不同，可能不是同一實體；未自動判定，請覆核")]
    [InlineData("equal valid registration and IMO numbers, company on both sides", IdentityDecision.Match, null, Match, Exact, null)]
    // Both blocks on one equal IMO number (another IMO number on the record, different registration numbers of one
    // registry): the doc names no order between the two notes; the code shows the other number of its kind (pinned).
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
    [InlineData("record type Person", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type Person with a trailing space", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type PERSON", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type Individual", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type Natural Person", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type 自然人", IdentityDecision.Review, Stage3Rows.NoSupport, PersonRecord, null, null)]
    [InlineData("record type empty", Probable, Row2, Agreement, Exact, null)]
    [InlineData("record type blank", Probable, Row2, Agreement, Exact, null)]
    [InlineData("record type Unknown", Probable, Row2, Agreement, Exact, null)]
    [InlineData("record type Non-Individual", Probable, Row2, Agreement, Exact, null)]
    [InlineData("record type Legal Person", Probable, Row2, Agreement, Exact, null)]
    [InlineData("record type 個人獨資", Probable, Row2, Agreement, Exact, null)]
    [InlineData("vessel record type in full width", IdentityDecision.Match, null, Match, Exact, null, SameImo)]
    [InlineData("organisation record type in full width", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("leading zeros", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null)]
    [InlineData("different number", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null)]
    [InlineData("different IMO number", IdentityDecision.Review, Stage3Rows.Conflict, Conflicting, Conflict, null)]
    [InlineData("equal values without a digit, so no key", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("equal number under another jurisdiction", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("equal number, profile without a jurisdiction", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject country HK, equal 8 digits", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    // The one country the subject names is the tax field's jurisdiction: an equal HK number compares; HK has no format, so no MATCH.
    [InlineData("subject country HK, equal number of HK", Probable, Row2, Agreement, Exact, null)]
    // Several countries, none TW: no jurisdiction, so the tax field compares with neither of the record's numbers.
    [InlineData("subject countries HK and JP, equal numbers of both", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    // One equal pair labelled a uniform number on both sides is enough, beside another equal pair with a generic label.
    [InlineData("equal number, one of two equal pairs labelled a uniform number on both sides", IdentityDecision.Match, null, Match, Exact, null)]
    // Eight characters with a letter whose code would pass the check (D counts 20, so 2: total 45): letters are no 統一編號.
    [InlineData("equal 7 digits and a letter that would pass the check", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject IMO number against a profile registration number", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject without a number", IdentityDecision.Review, Row5, NameAgreement, SubjectMissing, null)]
    [InlineData("vessel profile without documents", IdentityDecision.Review, null, NonPerson, ProfileMissing, null)]
    [InlineData("natural-person subject, equal number", IdentityDecision.Review, null, NonPerson, null, null)]
    [InlineData("subject typed Natural Person (sole proprietor), equal number", Probable, Row2, Agreement, Exact, null)]
    [InlineData("subject typed 公司, equal number", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("profile issuer written [TW] Taiwan", IdentityDecision.Match, null, Match, Exact, null)]
    [InlineData("profile issuer written [TW] Japanese registry", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
    [InlineData("subject document issuer written [TW] Japanese registry", IdentityDecision.Review, Row5, NameAgreement, Uncertain, null)]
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
            "subject nationality written Taiwan" => (s with { Nationalities = ["Taiwan"] }, p),
            "subject nationality written 中華民國" => (s with { Nationalities = ["中華民國"] }, p),
            "subject nationalities TW and HK" => (s with { Nationalities = ["TW", "HK"] }, p),
            "subject nationality given, not a country" => (s with { Nationalities = ["Atlantis"], Addresses = [InTaiwan] }, p),
            "subject nationality read as ambiguous" => (Unreadable(s), p),
            "subject nationality placeholder text" => (s with { Nationalities = [], Findings = ["PLACEHOLDER_TEXT:國籍 1"], Addresses = [InTaiwan] }, p),
            "subject nationality ambiguous, sole proprietor" => (Unreadable(s) with { PartyType = "Natural Person (sole proprietor)" }, p),
            "subject nationality ambiguous, generic label on the profile" => (Unreadable(s), Entity(Registration(Number, label: "公司登記"))),
            "subject nationality ambiguous, natural-person subject with a tax field" => (Unreadable(s) with { PartyType = "個人" }, p),
            "subject nationality ambiguous, names differ" => (Unreadable(s), p with { Names = ["宏遠投資股份有限公司"] }),
            "subject nationality ambiguous, different number" => (Unreadable(s), Entity(Registration("24536817"))),
            "subject nationality ambiguous, profile registered in HK" => (Unreadable(s), Entity(Registration(Number, "HK"))),
            "subject nationality ambiguous, profile without a country" => (Unreadable(s), Entity(Registration(Number, null))),
            "subject nationality ambiguous, equal number failing the check" => (Unreadable(Company("53917463")), Entity(Registration("53917463"))),
            "subject nationality ambiguous beside HK" => (s with { Nationalities = ["HK"], Findings = [$"{Findings.Ambiguous}:國籍 2"] }, p),
            "subject nationality ambiguous, profile holds a second number of the registry" => (Unreadable(s), Entity(Registration("86427531"), Registration(Number))),
            "subject nationality ambiguous, vessel record" => (Unreadable(s), p with { RecordType = "Vessel" }),
            "subject without a nationality, a finding on another field" => (s with { Nationalities = [], Findings = [$"{Findings.Ambiguous}:地址", "PLACEHOLDER_TEXT:電話"] }, p),
            "several IMO numbers on the profile, one equal" => (Vessel(), Ship(ImoNumber("IMO 9234563"), ImoNumber("IMO 9123453"))),
            "equal number, no pair of names the same" => (s with { Names = [Firm, "Dingsheng Asset Management Co."] },
                p with { Names = ["宏遠投資股份有限公司", "Hongyuan Investment Co."] }),
            "equal number, one pair of several names the same" => (s with { Names = [Firm, "Dingsheng Asset Management Co."] },
                p with { Names = ["宏遠投資股份有限公司", Firm] }),
            "subject tax number TW beside a document of another country" => (s with { Document = Registration("24536817", "HK") }, p),
            "equal 8 digits failing the check" => (Company("53917463"), Entity(Registration("53917463"))),
            "equal 7 digits" => (Company("5391746"), Entity(Registration("5391746"))),
            "equal 9 digits" => (Company("539174621"), Entity(Registration("539174621"))),
            "equal letters in another case" => (Company("ab123456"), Entity(Registration("AB123456"))),
            "national ID in the tax field" => (Company("A123456789"), Entity(Registration("A123456789"))),
            "profile holds a second number of the registry" => (s, Entity(Registration("86427531"), Registration(Number))),
            "subject holds a second number of the registry" => (s with { Document = Registration("24536817") }, p),
            "vessel record with an equal registration number" => (s, p with { RecordType = "Vessel" }),
            "equal valid IMO number of a vessel, flag on one side only" => (Vessel(), Ship(ImoNumber("IMO 9123453"))),
            "equal valid IMO number, IMO prefix on one side only" => (Vessel(), Ship(ImoNumber(Imo))),
            "equal valid IMO number written with separators" => (Vessel("IMO 912-3453"), Ship(ImoNumber("912.3453"))),
            "equal valid IMO number written twice on the profile" => (Vessel(), Ship(ImoNumber(Imo), ImoNumber("IMO 9123453"))),
            "vessel record type written in another case with spaces" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = " SHIP " }),
            "equal valid IMO number, names differ" => (Vessel(), Ship(ImoNumber(Imo)) with { Names = ["宏遠投資股份有限公司"] }),
            // Masked on one side: no name to show there, so no names-differ note.
            "equal valid IMO number, the subject ship's name masked" => (Vessel() with { Names = ["鼎盛○○管理股份有限公司"] },
                Ship(ImoNumber(Imo)) with { Names = ["宏遠投資股份有限公司"] }),
            "company profile carrying the ship's IMO number" => (Vessel(), Entity(ImoNumber(Imo)) with { Names = ["宏遠航運股份有限公司"] }),
            "aircraft profile carrying the ship's IMO number" => (Vessel(), Entity(ImoNumber(Imo)) with { Names = ["宏遠航空"], RecordType = "Aircraft" }),
            "operating company against the vessel record" => (Operator() with { TaxId = null }, Ship(ImoNumber(Imo))),
            "equal 7-digit IMO number failing the check digit" => (Vessel("IMO9123456"), Ship(ImoNumber("9123456"))),
            "equal 6-digit IMO number" => (Vessel("IMO912345"), Ship(ImoNumber("912345"))),
            "equal 8-digit IMO number" => (Vessel("IMO91234530"), Ship(ImoNumber("91234530"))),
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
            "record type Person" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Person" }),
            "record type Person with a trailing space" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Person " }),
            "record type PERSON" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "PERSON" }),
            "record type Individual" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Individual" }),
            "record type Natural Person" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Natural Person" }),
            "record type 自然人" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "自然人" }),
            // Neither a person nor an organisation or a vessel: the entity decision, which concludes nothing on it; the
            // equal valid IMO number is PROBABLE_MATCH.
            "record type empty" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "" }),
            "record type blank" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "   " }),
            "record type Unknown" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Unknown" }),
            // Words the natural-person vocabulary rejects: not a person record, so the entity decision, which concludes nothing.
            "record type Non-Individual" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Non-Individual" }),
            "record type Legal Person" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Legal Person" }),
            "record type 個人獨資" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "個人獨資" }),
            // The record type is folded as the subject's party type is (NFKC, then trimmed).
            "vessel record type in full width" => (Vessel(), Ship(ImoNumber(Imo)) with { RecordType = "Ｖｅｓｓｅｌ " }),
            "organisation record type in full width" => (s, p with { RecordType = "Ｅｎｔｉｔｙ" }),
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
            // Neither a natural person's nor a legal person's type: the entity decision, which does not conclude on it.
            "subject typed Natural Person (sole proprietor), equal number" => (s with { PartyType = "Natural Person (sole proprietor)" }, p),
            "subject typed 公司, equal number" => (s with { PartyType = "公司" }, p),
            // An issuer held as written is read strictly: the bracket code counts only when the text names the same country.
            "profile issuer written [TW] Taiwan" => (s, Entity(Registration(Number, "[TW] Taiwan"))),
            "profile issuer written [TW] Japanese registry" => (s, Entity(Registration(Number, "[TW] Japanese registry"))),
            "subject document issuer written [TW] Japanese registry" => (Company(null) with { Document = Registration(Number, "[TW] Japanese registry") }, p),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, null),
        };

        // A person record (Person, Individual, Natural Person, 自然人, in any case and spacing) is compared as a person: an
        // entity identifier is no document of a person, so the equal IMO number is not read, the name alone is a
        // prerequisite (row 6), and neither side has a comparable person document or a full birth date.
        var r = IdentityDecisionPolicy.Decide(s, p);
        var e = r.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier);
        Assert.Equal((decision, row, codes), (r.Decision, r.Stage3Row, string.Join(",", r.ReasonCodes)));
        Assert.Equal((identifier, note), (e?.Status, e?.Note));
        // The identifier that decided (or would have): SAME_IMO_NUMBER only where the IMO number is the one.
        if (identifier == Exact) Assert.Equal(detail, e!.Detail);
    }

    // A legal person against a list vendor's organisation record (identity-adjudication.md#organisation-name-comparison): the
    // names are compared by the organisation name comparison, all forms on each side, the best level kept. A name agreement
    // alone is REVIEW, ENTITY_NAME_AGREEMENT, row 5 for a full name or a stem of 4 characters or more, no row for a shorter
    // stem; names that differ never conclude NO_MATCH; the identifier rules are unchanged by the names. Stems by hand:
    // 鼎盛資產管理股份有限公司 and 鼎盛資產管理有限公司 → 鼎盛資產管理 (6); 鼎盛有限公司 and 鼎盛股份有限公司 → 鼎盛 (2);
    // DINGSHENG ASSET MANAGEMENT (Co., Ltd. and Ltd dropped as Latin legal forms). Names that differ are CONFLICT on the NAME
    // evidence (never an agreement); names with no script in common (only Chinese against only Latin) are not compared:
    // UNCERTAIN, NOT_COMPARABLE_CROSS_SCRIPT, no names-differ note. A senior manager of the same name comes before the name. A vessel record, a natural-person
    // subject and a Person record are compared by the person-name comparison (no organisation comparison on the evidence).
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
        // The organisation comparison is carried on the NAME evidence exactly when the pair is compared as organisations.
        Assert.Equal(p.RecordType == "Entity" && s.PartyType == "法人", name.OrganisationNames is not null);
        Assert.Equal(note, r.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Note);
    }

    // A Taiwan number concludes only when both sides label it a uniform number (the customer's tax field 稅號/統一編號, or
    // 統一編號, 營利事業統一編號, 公司統一編號); a generic registration label on either side compares but never concludes.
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
    [InlineData("subject", "商業登記", Probable, Agreement)]
    [InlineData("subject", "Registration Number", Probable, Agreement)]
    [InlineData("subject", "Company Registration", Probable, Agreement)]
    [InlineData("subject", "Company Registration Number", Probable, Agreement)]
    [InlineData("subject", "Company Identification Number", Probable, Agreement)]
    public void A_taiwan_number_concludes_only_labelled_a_uniform_number_on_both_sides(string side, string label, IdentityDecision decision, string codes)
    {
        // The subject side is its document (no tax field); the other side keeps 統一編號.
        var (s, p) = side == "profile"
            ? (Company(Number), Entity(Registration(Number, label: label)))
            : (Company(null) with { Document = Registration(Number, label: label) }, Entity(Registration(Number)));

        var r = IdentityDecisionPolicy.Decide(s, p);

        Assert.Equal((decision, codes), (r.Decision, string.Join(",", r.ReasonCodes)));
    }
}
