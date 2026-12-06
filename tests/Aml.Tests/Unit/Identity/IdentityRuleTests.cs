using Aml.Core.Identity;
using Aml.Core.Cases;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using static Aml.Core.Shared.ComparisonStatus;

namespace Aml.Tests.Unit.Identity;

/// <summary>Rules without a dedicated Golden Case yet, tested on minimal synthetic data.</summary>
public class IdentityRuleTests
{
    private static ScreenedSubject Subject(string name, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, [name], Gender.Male, dob ?? new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

    private static SourceProfile Profile(params string[] names) =>
        new("DJ:1", Gender.Male, names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    private static NewsItem News(string text, PartialDate? on = null) =>
        new("1", "DOC1", "標題", "某報", on ?? new PartialDate(2026, 3, 1), text);

    private static PartialDate? Date(string? value) => value is null ? null : PartialDate.Parse(value);

    [Theory]
    [InlineData("鍾仁聲", "鐘仁聲")]
    [InlineData("张家豪", "張家豪")]
    [InlineData("ＷＡＮＧ ＭＩＮＧ", "Wang Ming")]   // full-width Latin, NFKC
    public void Controlled_variants_and_NFKC_make_names_exact(string subject, string profile)
    {
        var (status, _) = NameComparison.CompareNames([subject], [profile]);
        Assert.Equal(Exact, status);
    }

    [Fact]
    public void Variant_match_is_disclosed_and_distinct_surnames_never_fold()
    {
        Assert.Equal((Exact, Findings.VariantCharacters), NameComparison.CompareNames(["鍾仁聲"], ["鐘仁聲"]));
        Assert.Equal((Exact, (string?)null), NameComparison.CompareNames(["鐘仁聲"], ["鐘仁聲"]));
        Assert.Equal(Partial, NameComparison.CompareNames(["涂志明"], ["塗志明"]).Status);
        Assert.Equal(Partial, NameComparison.CompareNames(["鍾仁聲"], ["鐘任聲"]).Status); // 仁/任 differ in reading and are not folded
    }

    [Theory]
    [InlineData("CHUNG JEN-SHENG", "Zhong Ren Sheng")]   // Taiwanese passport vs Hanyu Pinyin
    [InlineData("JHONG JENN SHENG", "Ren Sheng Zhong")]  // Tongyong-style spelling, given-first order
    [InlineData("Hsieh Chih-Hung", "XIE ZHI HONG")]       // Wade-Giles
    public void Romanization_variants_are_partial_and_disclosed(string subject, string profile) =>
        Assert.Equal((Partial, Findings.RomanizationVariant), NameComparison.CompareNames([subject], [profile]));

    [Fact]
    public void Romanization_needs_every_syllable_and_never_reaches_chinese()
    {
        Assert.NotEqual(Findings.RomanizationVariant, NameComparison.CompareNames(["CHUNG JEN"], ["Zhong Ren Sheng"]).Detail);
        Assert.NotEqual(Findings.RomanizationVariant, NameComparison.CompareNames(["CHUNG JEN SHENG"], ["Zhong Lin Sheng"]).Detail);
        Assert.NotEqual(Findings.RomanizationVariant, NameComparison.CompareNames(["CHUNG JEN SHENG"], ["鍾仁聲"]).Detail);
    }

    [Fact]
    public void Name_similarity_is_disclosed_on_partial_only()
    {
        var (status, detail) = NameComparison.CompareNames(["張文華"], ["張文樺"]);
        Assert.Equal(Partial, status);
        Assert.Equal("NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.82，Levenshtein 1，DISSIMILAR）", detail);
        Assert.Equal(3, Similarity.Levenshtein("KITTEN", "SITTING"));
        Assert.Equal(0.961, Similarity.JaroWinkler("MARTHA", "MARHTA"), 3);
    }

    [Fact]
    public void Name_similarity_exactly_at_the_threshold_is_similar()
    {
        // Five of six letters agree in place with a one-letter common prefix: Jaro-Winkler is exactly 0.90.
        Assert.Equal(NameComparison.NameSimilarityThresholdLatin, Similarity.JaroWinkler("KARINA", "KORINA"));
        Assert.Equal((Partial, "NOT_IDENTICAL_AFTER_NORMALIZATION（Jaro-Winkler 0.90，Levenshtein 1，SIMILAR）"),
            NameComparison.CompareNames(["KARINA"], ["KORINA"]));
    }

    [Fact]
    public void A_dob_more_than_two_years_off_is_the_validated_hard_conflict_and_closer_is_agreement_within_tolerance()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華") with { DatesOfBirth = [new PartialDate(1982, 5, 21)] });
        Assert.Equal(ComparisonStatus.Conflict, r.Evidence[EvidenceGroup.DateOfBirth].Status);
        Assert.Equal((ReasonCodes.FullDobConflict, (int?)null, IdentityDecision.NoMatch), (r.HardConflict, r.Stage3Row, r.Decision));
        Assert.Equal([ReasonCodes.FullDobConflict], r.ReasonCodes);

        var year = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華") with { DatesOfBirth = [new PartialDate(1977)] });
        Assert.Equal((ReasonCodes.DobConflict, IdentityDecision.NoMatch), (year.HardConflict, year.Decision));

        var near = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華") with { DatesOfBirth = [new PartialDate(1981, 5, 20)] });
        Assert.Equal((Direction.Support, Partial, Strength.Low, ReasonCodes.DobAgreesWithinTolerance),
            (near.Evidence[EvidenceGroup.DateOfBirth].Direction, near.Evidence[EvidenceGroup.DateOfBirth].Status, near.Evidence[EvidenceGroup.DateOfBirth].Strength, near.Evidence[EvidenceGroup.DateOfBirth].Detail));
        Assert.Equal("客戶 1980-05-20、名單 1981-05-20，相差 365 天，未逾 2 年，依出生日期容許規則視為相符", near.Evidence[EvidenceGroup.DateOfBirth].Note);
        Assert.Equal((4, IdentityDecision.ProbableMatch), (near.Stage3Row, near.Decision)); // as a birth year agreeing
    }

    [Fact]
    public void One_agreeing_dob_among_several_is_support_not_conflict()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華"),
            Profile("張文華") with { DatesOfBirth = [new PartialDate(1979, 1, 1), new PartialDate(1980, 5, 20)] }); // within 2 years
        Assert.Equal(Exact, r.Evidence[EvidenceGroup.DateOfBirth].Status);
        Assert.Equal(4, r.Stage3Row);
    }

    [Fact]
    public void Support_without_agreeing_prerequisites_is_row_5()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文樺") with { DatesOfBirth = [new PartialDate(1980)] });
        Assert.Equal((5, IdentityDecision.Review), (r.Stage3Row, r.Decision));
        Assert.Equal(ReasonCodes.PartialSupportOnly, r.ReasonCodes[0]);
    }

    private static readonly Document NationalId = new("TW_NATIONAL_ID", "A123456789");

    [Fact]
    public void Same_document_key_and_name_decide_before_the_stage_three_table()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId },
            Profile("張文華") with { Documents = [new("TW_NATIONAL_ID", "a123456789", "TW")] });
        Assert.Equal(Strength.Unique, r.Evidence[EvidenceGroup.Document].Strength);
        Assert.Equal(((int?)null, IdentityDecision.Match), (r.Stage3Row, r.Decision));
        Assert.Equal(["DIRECT_DOCUMENT_MATCH", ReasonCodes.UniqueIdentifierAgreement], r.ReasonCodes);
    }

    [Theory]
    [InlineData("PASSPORT", "A123XXXX89", "A123xxxx89")]
    [InlineData("PASSPORT", "A123ＯＯＯＯ89", "A123OOOO89")]
    [InlineData("PASSPORT", "UNKNOWN", "UNKNOWN")]
    [InlineData("PASSPORT", "1980-05-20", "1980-05-20")]
    [InlineData("PASSPORT", "1900-01-01", "1900-01-01")]
    [InlineData("PASSPORT", "ID A123456789", "ID A123456789")]
    [InlineData("PASSPORT", "ID: A123456789", "ID: A123456789")]
    [InlineData("PASSPORT", "A123456789 / B987654321", "A123456789 / B987654321")]
    [InlineData("PASSPORT", "É12345678", "E12345678")]
    [InlineData("PASSPORT", "****", "????")]
    [InlineData("PASSPORT", "A123○○○○89", "A123○○○○89")]
    [InlineData("PASSPORT", "///", "...")]
    [InlineData("PASSPORT", "00000000", "00000000")]
    [InlineData("PASSPORT", "ID - P00123456", "ID - P00123456")]
    // A run of three of the same X or O in any case or width, a date with separators, a label
    // word followed by white space.
    [InlineData("PASSPORT", "Pooo12345", "PＯＯＯ12345")]
    [InlineData("PASSPORT", "PAXXX1234", "PAxxx1234")]
    [InlineData("PASSPORT", "1980/05/20", "1980/05/20")]
    [InlineData("PASSPORT", "1980.05.20", "1980.05.20")]
    [InlineData("PASSPORT", "1980-05", "1980-05")]
    [InlineData("PASSPORT", "069/05/20", "069/05/20")]
    [InlineData("PASSPORT", "NO. 1234567", "NO. 1234567")]
    [InlineData("PASSPORT", "NO 1234567", "NO 1234567")]
    [InlineData("PASSPORT", "PASSPORT P00123456", "PASSPORT P00123456")]
    [InlineData("PASSPORT", "DOB 19800520", "DOB 19800520")]
    // Other label words before a space, unmistakable ones before - or ., NO. before a digit.
    [InlineData("PASSPORT", "DOC P00123456", "DOC P00123456")]
    [InlineData("PASSPORT", "DOCUMENT P00123456", "DOCUMENT P00123456")]
    [InlineData("PASSPORT", "NUMBER P00123456", "NUMBER P00123456")]
    [InlineData("PASSPORT", "PASSPORT-P00123456", "PASSPORT-P00123456")]
    [InlineData("PASSPORT", "DOC-P00123456", "DOC-P00123456")]
    [InlineData("PASSPORT", "DOCUMENT-P00123456", "DOCUMENT-P00123456")]
    [InlineData("PASSPORT", "NUMBER.P00123456", "NUMBER.P00123456")]
    [InlineData("PASSPORT", "DOB-19800520", "DOB-19800520")]
    [InlineData("PASSPORT", "NO.1234567", "NO.1234567")]
    [InlineData("PASSPORT", "P00123456-P00987654", "P00123456-P00987654")]
    [InlineData("PASSPORT", "N/A", "NULL")]
    [InlineData("TW_NATIONAL_ID", "A123456788", "A123456788")]
    public void Invalid_document_numbers_neither_match_nor_downgrade_a_real_dob_conflict(string type, string number, string candidate)
    {
        var s = Subject("張文華") with { Document = new(type, number, "TW") };
        var p = Profile("張文華") with { Documents = [new(type, candidate, "TW")] };
        var identity = IdentityDecisionPolicy.Decide(s, p);
        Assert.False(EvidenceBuilder.AreComparable(s.Document, p.Documents[0]));
        Assert.Equal((SubjectMissing, Strength.None, IdentityDecision.Review),
            (identity.Evidence[EvidenceGroup.Document].Status, identity.Evidence[EvidenceGroup.Document].Strength, identity.Decision));
        var conflict = IdentityDecisionPolicy.Decide(s, p with { DatesOfBirth = [new PartialDate(1950, 3, 12)] });
        Assert.Equal(IdentityDecision.NoMatch, conflict.Decision);
        Assert.Equal([ReasonCodes.FullDobConflict], conflict.ReasonCodes);
    }

    // A Profile finding that only says a value is absent (a gender or document number that is not a value) is no source
    // quality concern: beside a validated hard conflict the pair stays NO_MATCH. Control: an
    // unparseable Profile birth date downgrades it.
    [Theory]
    [InlineData("UNPARSEABLE:性別", IdentityDecision.NoMatch)]
    [InlineData("UNPARSEABLE:證件號碼", IdentityDecision.NoMatch)]
    [InlineData("UNPARSEABLE:Date of Birth", IdentityDecision.Review)]
    public void An_absent_value_finding_does_not_downgrade_a_validated_hard_conflict(string finding, IdentityDecision decision)
    {
        var identity = IdentityDecisionPolicy.Decide(Subject("張文華", new PartialDate(1980, 5, 20)),
            Profile("張文華") with { DatesOfBirth = [new PartialDate(1950, 3, 12)], Findings = [finding] });
        Assert.Equal((decision, ReasonCodes.FullDobConflict), (identity.Decision, identity.HardConflict));
    }

    // 1970-01-01 is a real date: a customer born on it against a Profile born 1995 is a full DOB conflict.
    [Fact]
    public void A_customer_born_on_1_january_1970_is_compared_as_a_real_date()
    {
        var identity = IdentityDecisionPolicy.Decide(Subject("張文華", PartialDate.Parse("1970-01-01")),
            Profile("張文華") with { DatesOfBirth = [new PartialDate(1995, 5, 20)] });
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.FullDobConflict), (identity.Decision, identity.HardConflict));
    }

    // A real document number is kept: the same number on both sides is a direct document match.
    [Theory]
    [InlineData("A123456(A)")]       // a check letter in brackets
    [InlineData("A123456(0)")]
    [InlineData("AB 1234567")]       // a two-letter series and a space
    [InlineData("HK 123456")]
    [InlineData("NO-1234567")]
    [InlineData("ID-1234567")]
    [InlineData("ID-P00123456")]
    [InlineData("AXOX12345")]        // a mixed run of X and O is no mask
    [InlineData("19850615")]         // eight bare digits are a number
    public void Real_document_numbers_are_kept(string number)
    {
        var doc = new Document("PASSPORT", number, "TW");
        var identity = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = doc }, Profile("張文華") with { Documents = [doc] });
        Assert.Equal((Exact, IdentityDecision.Match), (identity.Evidence[EvidenceGroup.Document].Status, identity.Decision));
    }

    // A placeholder written as a number: one digit after a letter prefix, or a plain run of digits over the whole number.
    [Theory]
    [InlineData("P0000000", "PASSPORT", false)]
    [InlineData("AB1111111", "PASSPORT", false)]
    [InlineData("1234567", "PASSPORT", false)]
    [InlineData("0123456", "PASSPORT", false)]
    [InlineData("7654321", "PASSPORT", false)]
    [InlineData("9876543210", "PASSPORT", false)]
    [InlineData("P1234567", "PASSPORT", true)]          // a run after a letter is not caught
    [InlineData("8901234", "PASSPORT", true)]           // a run that wraps is not caught
    [InlineData("0000000A", "PASSPORT", true)]          // digits before a letter are not caught
    [InlineData("1234568", "PASSPORT", true)]
    [InlineData("A123456789", "TW_NATIONAL_ID", true)]  // a valid check digit is never caught
    [InlineData("F222222222", "TW_NATIONAL_ID", true)]
    [InlineData("J111111111", "TW_NATIONAL_ID", true)]
    public void Placeholder_numbers_are_no_numbers(string number, string type, bool kept) =>
        Assert.Equal(kept, DocumentNumbers.ComparableKey(number, type) is not null);

    // Changed for the direct document match: a placeholder number, or a type not issued to one natural person (agreeing as
    // LOW support), no longer concludes; with no Profile birth date the pair is row 6 or row 5.
    [Theory]
    [InlineData("PASSPORT", "P0000000", Stage3Rows.NoSupport)]
    [InlineData("PASSPORT", "1234567", Stage3Rows.NoSupport)]
    [InlineData("FAMILY_CARD", "F0938271", Stage3Rows.PartialSupport)]
    [InlineData("MEMBERSHIP_CARD", "P00123456", Stage3Rows.PartialSupport)]
    public void A_placeholder_number_or_a_type_of_no_one_person_never_makes_a_direct_document_match(string type, string number, int row)
    {
        var doc = new Document(type, number, "TW");
        var identity = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = doc }, Profile("張文華") with { Documents = [doc] });
        Assert.Equal((IdentityDecision.Review, (int?)row), (identity.Decision, identity.Stage3Row));
        Assert.DoesNotContain("DIRECT_DOCUMENT_MATCH", identity.ReasonCodes);
    }

    [Theory]
    [InlineData("UNKNOWN", "TW")]
    [InlineData("N/A", "TW")]
    [InlineData("-", "TW")]
    [InlineData("無", "TW")]
    [InlineData("REGISTRATION_NUMBER", "TW")]
    [InlineData("PASSPORT", "N/A")]
    [InlineData("PASSPORT", "UNKNOWN")]
    [InlineData("PASSPORT", "-")]
    [InlineData("PASSPORT", "XX")]
    [InlineData("PASSPORT", "no")]   // lower-case alpha-2 is no code
    [InlineData("PASSPORT", "in")]
    [InlineData("PASSPORT", "[TW] Japan")]   // a code and a different country name
    public void Unstated_or_inapplicable_document_metadata_does_not_agree(string type, string country)
    {
        var doc = new Document(type, "P00123456", country);
        var identity = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = doc }, Profile("張文華") with { Documents = [doc] });
        Assert.Equal((Strength.None, IdentityDecision.Review), (identity.Evidence[EvidenceGroup.Document].Strength, identity.Decision));
    }

    [Theory]
    [InlineData("P00123456", Exact, IdentityDecision.Match)]
    [InlineData("P00654321", Conflict, IdentityDecision.Review)]
    public void Real_document_metadata_is_compared_trimmed_and_without_regard_to_case(string number, ComparisonStatus status, IdentityDecision decision)
    {
        var s = Subject("張文華") with { Document = new("PASSPORT", "Ｐ００１２３４５６", "TW") };
        var p = Profile("張文華") with { Documents = [new(" passport ", number, " TW ")] };
        var identity = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((status, decision), (identity.Evidence[EvidenceGroup.Document].Status, identity.Decision));
    }

    [Theory]
    [InlineData("")]
    [InlineData("N/A")]
    [InlineData("UNKNOWN")]
    [InlineData("na")]   // lower-case alpha-2 is no code
    [InlineData("in")]
    public void Direct_record_country_non_values_are_missing_not_agreement(string raw)
    {
        var identity = IdentityDecisionPolicy.Decide(Subject("張文華") with { Nationalities = [raw] }, Profile("張文華") with { Citizenship = [raw] });
        Assert.Equal(SubjectMissing, identity.Evidence[EvidenceGroup.Nationality].Status);
    }

    // On a typed record an exact upper-case ISO alpha-2 code is that country: NO is Norway, NA
    // Namibia, for a document's issuing country and for nationality, also after a CaseJson round trip.
    [Theory]
    [InlineData("NO", "NO", Exact, IdentityDecision.Match)]
    [InlineData("NA", "NA", Exact, IdentityDecision.Match)]
    [InlineData("NO", "NA", Conflict, IdentityDecision.Review)]
    public void A_typed_alpha_2_code_is_its_country(string subjectCountry, string profileCountry, ComparisonStatus nationality, IdentityDecision decision)
    {
        var s = Subject("張文華") with { Nationalities = [subjectCountry], Document = new("PASSPORT", "P00123456", subjectCountry) };
        var p = Profile("張文華") with { Citizenship = [profileCountry], Documents = [new("PASSPORT", "P00123456", profileCountry)] };
        foreach (var (subject, profile) in new[] { (s, p), (RoundTrip(s), RoundTrip(p)) })
        {
            var identity = IdentityDecisionPolicy.Decide(subject, profile);
            Assert.Equal((nationality, decision), (identity.Evidence[EvidenceGroup.Nationality].Status, identity.Decision));
        }
    }

    // An issuing country read as ambiguous is no country, and a TW_ type does not make it Taiwan, also after a round trip.
    [Fact]
    public void An_ambiguous_issuing_country_stays_ambiguous_through_a_round_trip()
    {
        var s = Subject("張文華") with { Document = new("TW_NATIONAL_ID", "A123456789") { IssuingCountryAmbiguous = true } };
        var p = Profile("張文華") with { Documents = [new("TW_NATIONAL_ID", "A123456789", "TW")] };
        foreach (var subject in new[] { s, RoundTrip(s) })
        {
            Assert.True(subject.Document!.IssuingCountryAmbiguous);
            var identity = IdentityDecisionPolicy.Decide(subject, p);
            Assert.Equal((SubjectMissing, IdentityDecision.Review), (identity.Evidence[EvidenceGroup.Document].Status, identity.Decision));
        }
        Assert.False(RoundTrip(s with { Document = new("TW_NATIONAL_ID", "A123456789") }).Document!.IssuingCountryAmbiguous);
    }

    private static T RoundTrip<T>(T value) =>
        System.Text.Json.JsonSerializer.Deserialize<T>(System.Text.Json.JsonSerializer.Serialize(value, CaseJson.Options), CaseJson.Options)!;

    [Theory]
    [InlineData("subject document absent", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("list document absent", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("number differs", IdentityDecision.Review, Stage3Rows.Conflict)]
    [InlineData("type differs", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("subject issuing country absent", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("list issuing country absent", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("both issuing countries absent", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("issuing country differs", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("name disagrees", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("native name differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("evidence conflicts", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("pending impossible role", IdentityDecision.Review, null, ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("validated hard conflict downgraded by the agreeing document", IdentityDecision.Review, null, ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.SourceQualityDowngrade)]
    [InlineData("not deceased with death within tolerance", IdentityDecision.Review, null, null, ReasonCodes.SourceQualityDowngrade)]
    [InlineData("contradictory Profile national IDs beside an agreeing passport", IdentityDecision.Review, null, null, ReasonCodes.SourceQualityDowngrade)]
    [InlineData("downgraded hard conflict", IdentityDecision.Review, null, ReasonCodes.FullDobConflict, ReasonCodes.SourceQualityDowngrade)]
    [InlineData("not a Person record", IdentityDecision.Review, null)]
    [InlineData("model-read person", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("entity subject", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("number masked on one side", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("number masked on both sides", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("number masked with another mark on both sides", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("number masked with another mark beside the shorter number", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("number one repeated character", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("number shorter than four", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("type null on both sides", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("type blank on both sides", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("issuing country blank on both sides", IdentityDecision.Review, Stage3Rows.NoSupport)]
    [InlineData("death before account opening", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.DeathBeforeAccountOpening)]
    [InlineData("notes state a far birth date", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NotesBirthDateConflict)]
    [InlineData("news birth date differs from an agreeing Profile DOB", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NewsBirthDateDifference)]
    [InlineData("news gender differs from an agreeing Profile gender", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NewsGenderDifference)]
    [InlineData("stated age differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData("stated age in full-width digits differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData("uncertain stated age differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData("a Direction.Conflict group: news gender without a Profile gender", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NewsGenderDifference)]
    public void A_blocked_direct_match_uses_the_remaining_identity_evidence(string blocker, IdentityDecision decision, int? row,
        string? hardConflict = null, string? additionalReason = null)
    {
        var doc = new Document("PASSPORT", "P00123456", "TW");
        var s = Subject("張文華") with { Names = ["張文華", "Chang Wen-Hua"], Document = doc };
        var p = Profile("張文華", "Chang Wen-Hua") with { Documents = [doc] };
        Assert.Equal(IdentityDecision.Match, IdentityDecisionPolicy.Decide(s, p).Decision);
        var withDob = p with { DatesOfBirth = [new PartialDate(1980, 5, 20)] };

        (s, p) = blocker switch
        {
            "number masked on one side" => (s, p with { Documents = [doc with { Number = "P00***456" }] }),
            "number masked on both sides" => (s with { Document = doc with { Number = "P00***456" } }, p with { Documents = [doc with { Number = "P00???456" }] }),
            "number masked with another mark on both sides" => (s with { Document = doc with { Number = "P00●●●456" } }, p with { Documents = [doc with { Number = "P00###456" }] }),
            "number masked with another mark beside the shorter number" => (s with { Document = doc with { Number = "P00456" } }, p with { Documents = [doc with { Number = "P00×××456" }] }),
            "number one repeated character" => (s with { Document = doc with { Number = "111111111" } }, p with { Documents = [doc with { Number = "111111111" }] }),
            "number shorter than four" => (s with { Document = doc with { Number = "P01" } }, p with { Documents = [doc with { Number = "P01" }] }),
            "type null on both sides" => (s with { Document = doc with { Type = null } }, p with { Documents = [doc with { Type = null }] }),
            "type blank on both sides" => (s with { Document = doc with { Type = " " } }, p with { Documents = [doc with { Type = " " }] }),
            "issuing country blank on both sides" => (s with { Document = doc with { IssuingCountry = "" } }, p with { Documents = [doc with { IssuingCountry = "" }] }),
            "death before account opening" => (s with { AccountOpenedOn = new PartialDate(2020, 1, 1) }, p with { DateOfDeath = new PartialDate(2010, 1, 1) }),
            "notes state a far birth date" => (s, p with { Notes = new ProfileNotes("Profile: Chang Wen-Hua was born in 1950.", "名單資料_1.txt:1", [new ProfileNotePart("Profile", "Chang Wen-Hua was born in 1950.")]) }),
            "news birth date differs from an agreeing Profile DOB" => (s, withDob),
            "news gender differs from an agreeing Profile gender" => (s, p),
            "stated age differs" or "stated age in full-width digits differs" => (s, withDob),
            "uncertain stated age differs" => (s with { DateOfBirth = new PartialDate(1996, 3, 1) }, p),
            "a Direction.Conflict group: news gender without a Profile gender" => (s, p with { Gender = null }),
            "subject document absent" => (s with { Document = null }, p),
            "list document absent" => (s, p with { Documents = [] }),
            "number differs" => (s, p with { Documents = [doc with { Number = "P00654321" }] }),
            "type differs" => (s, p with { Documents = [NationalId with { Number = doc.Number }] }),
            "subject issuing country absent" => (s with { Document = doc with { IssuingCountry = null } }, p),
            "list issuing country absent" => (s, p with { Documents = [doc with { IssuingCountry = null }] }),
            "both issuing countries absent" => (s with { Document = doc with { IssuingCountry = null } }, p with { Documents = [doc with { IssuingCountry = null }] }),
            "issuing country differs" => (s, p with { Documents = [doc with { IssuingCountry = "JP" }] }),
            "name disagrees" => (s, p with { Names = ["林美玲"] }),
            "native name differs" => (s, p with { Names = ["章文華", "Chang Wen-Hua"] }),
            "evidence conflicts" => (s, p with { Citizenship = ["JP"] }),
            "pending impossible role" => (s, p with { Roles = [new ProfileRole("董事", "宏遠投資股份有限公司", new PartialDate(1997, 1))] }),
            "validated hard conflict downgraded by the agreeing document" => (s, p with { DateOfDeath = new PartialDate(1970) }),
            "not deceased with death within tolerance" => (s, p with { DateOfDeath = new PartialDate(1979, 1, 1), Deceased = false }),
            "contradictory Profile national IDs beside an agreeing passport" => (s, p with { Documents = [doc, NationalId, NationalId with { Number = "A124556788" }] }),
            "downgraded hard conflict" => (s, p with { DatesOfBirth = [new PartialDate(1975, 5, 20)] }),
            "not a Person record" => (s, p with { RecordType = "Company" }),
            "model-read person" => (s, p with { Findings = [Findings.ModelRead] }),
            "entity subject" => (s with { PartyType = "法人" }, p),
            _ => throw new ArgumentOutOfRangeException(nameof(blocker), blocker, null),
        };
        IReadOnlyList<NewsItem> news = blocker switch
        {
            "news birth date differs from an agreeing Profile DOB" => [News("張文華（1950年3月12日生）")],
            "news gender differs from an agreeing Profile gender" or "a Direction.Conflict group: news gender without a Profile gender" => [News("張文華（女）")],
            "stated age differs" => [News("張文華（70歲）")],
            "stated age in full-width digits differs" => [News("張文華（７０歲）")],
            "uncertain stated age differs" => [News("45歲的張文華表示不服判決。")],
            _ => [],
        };
        var identity = IdentityDecisionPolicy.Decide(s, p, news);
        Assert.Equal((decision, row, hardConflict), (identity.Decision, identity.Stage3Row, identity.HardConflict));
        if (additionalReason is not null) Assert.Contains(additionalReason, identity.ReasonCodes);
        if (blocker.StartsWith("a Direction.Conflict group", StringComparison.Ordinal))
            Assert.Contains(identity.Evidence.Values, v => v.Direction == Direction.Conflict);
        Assert.DoesNotContain("DIRECT_DOCUMENT_MATCH", identity.ReasonCodes);
    }

    // A Profile birth date 11 years off on the same day (DOB_CALENDAR_YEAR_PATTERN) is uncertain, not agreement: it blocks the
    // direct document match as strong counter-evidence (user, 2026-12-03); the agreeing passport leaves row 2, REVIEW HIGH outside.
    [Fact]
    public void A_calendar_pattern_birth_date_blocks_the_direct_document_match()
    {
        var doc = new Document("PASSPORT", "P00123456", "TW");
        var s = Subject("張文華") with { Names = ["張文華", "Chang Wen-Hua"], Document = doc };
        var p = Profile("張文華", "Chang Wen-Hua") with { Documents = [doc], DatesOfBirth = [new PartialDate(1969, 5, 20)] };
        var identity = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier, (string?)null),
            (identity.Decision, identity.Stage3Row, identity.HardConflict));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.DobCalendarYearPattern], identity.ReasonCodes);
    }

    // None of these is strong evidence against the pair.
    [Theory]
    [InlineData("romanisation variant")]
    [InlineData("several Profile birth dates, one agrees")]
    [InlineData("several Profile documents, one agrees")]
    [InlineData("an unparseable Profile field")]
    [InlineData("a stated age that cannot be compared")]
    [InlineData("a check digit in brackets on one side")]
    public void A_direct_match_holds_beside(string what)
    {
        var doc = new Document("PASSPORT", "P00123456", "TW");
        var s = Subject("張文華") with { Names = ["張文華", "Chang Wen-Hua"], Document = doc };
        var p = Profile("張文華", "Chang Wen-Hua") with { Documents = [doc] };
        IReadOnlyList<NewsItem> news = [];
        (s, p, news) = what switch
        {
            "romanisation variant" => (s, p with { Names = ["Zhang Wenhua"] }, news),
            "several Profile birth dates, one agrees" => (s, p with { DatesOfBirth = [new PartialDate(1980, 5, 20), new PartialDate(1955, 1, 1)] }, news),
            "several Profile documents, one agrees" => (s, p with { Documents = [doc, doc with { Number = "P00654321" }] }, news),
            "an unparseable Profile field" => (s, p with { Findings = ["UNPARSEABLE:Date of Birth"] }, news),
            "a stated age that cannot be compared" => (s with { DateOfBirth = new PartialDate(1980) }, p, [News("張文華（70歲）")]),
            "a check digit in brackets on one side" => (s with { Document = doc with { Number = "P0012345(6)" } }, p, news),
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        };
        var identity = IdentityDecisionPolicy.Decide(s, p, news);
        (EvidenceGroup Group, string? Detail)? marker = what switch
        {
            "romanisation variant" => (EvidenceGroup.Name, Findings.RomanizationVariant),
            "several Profile birth dates, one agrees" => (EvidenceGroup.DateOfBirth, Findings.ProfileMultipleDob),
            "a stated age that cannot be compared" => (EvidenceGroup.StatedAge, ReasonCodes.AgeNotComparable),
            _ => null,
        };
        if (marker is { } m) Assert.Equal(m.Detail, identity.Evidence[m.Group].Detail);
        Assert.Equal(IdentityDecision.Match, identity.Decision);
        Assert.Equal(["DIRECT_DOCUMENT_MATCH", ReasonCodes.UniqueIdentifierAgreement], identity.ReasonCodes);
    }

    [Fact]
    public void The_direct_document_predicate_rejects_source_quality_downgrade_on_its_own()
    {
        var s = Subject("張文華") with { Document = NationalId };
        var p = Profile("張文華") with { Documents = [NationalId] };
        var evidence = EvidenceBuilder.Build(s, p);
        Assert.True(DirectDocumentMatch.Holds(p, evidence, hardConflict: null, reasonCodes: []) && DirectDocumentMatch.Against(evidence, []).Count == 0);
        Assert.False(DirectDocumentMatch.Holds(p, evidence, hardConflict: null, reasonCodes: [ReasonCodes.SourceQualityDowngrade]));
    }

    [Fact]
    public void Different_number_for_the_same_key_is_a_conflict_and_other_documents_are_not_comparable()
    {
        var conflict = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = new("PASSPORT", "P00123456", "TW") },
            Profile("張文華") with { Documents = [new("PASSPORT", "P00654321", "TW")] });
        Assert.Equal((1, IdentityDecision.Review), (conflict.Stage3Row, conflict.Decision));
        Assert.Equal(ReasonCodes.DocumentIdentityConflict, conflict.ReasonCodes[0]);

        var passport = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId },
            Profile("張文華") with { Documents = [new("PASSPORT", "A123456789", "TW")] });
        Assert.Equal((Uncertain, "NOT_COMPARABLE"), (passport.Evidence[EvidenceGroup.Document].Status, passport.Evidence[EvidenceGroup.Document].Detail));
    }

    [Fact]
    public void A_dob_conflict_closes_the_pair_in_stage_1_before_a_document_conflict_reaches_row_1()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = new("PASSPORT", "P00123456", "TW") }, Profile("張文華") with
        { DatesOfBirth = [new PartialDate(1982, 5, 21)], Documents = [new("PASSPORT", "P00654321", "TW")] });
        Assert.Equal(((int?)null, IdentityDecision.NoMatch, ReasonCodes.FullDobConflict), (r.Stage3Row, r.Decision, r.HardConflict));

        // An agreeing document is UNIQUE support: the same DOB conflict is kept in REVIEW (SOURCE_QUALITY_DOWNGRADE).
        var agreeing = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId }, Profile("張文華") with
        { DatesOfBirth = [new PartialDate(1982, 5, 21)], Documents = [new("TW_NATIONAL_ID", "A123456789", "TW")] });
        Assert.Equal((IdentityDecision.Review, ReasonCodes.FullDobConflict), (agreeing.Decision, agreeing.HardConflict));
        Assert.Equal([ReasonCodes.FullDobConflict, ReasonCodes.SourceQualityDowngrade], agreeing.ReasonCodes);
    }

    [Theory]
    [InlineData(null, null, null, null, null, 4, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision)]
    [InlineData("2015", "2018", "2018", "2021", EvidenceDetails.SameOrganizationPossiblePeriod, 4, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision)]
    [InlineData("2021", null, "2016", "2019", EvidenceDetails.SameOrganizationNoCommonPeriod, 5, IdentityDecision.Review, ReasonCodes.PartialSupportOnly)]
    [InlineData("2015-03-01", "2019-06-30", "2016-01-01", "2018-12-31", EvidenceDetails.SameOrganizationSamePeriod, 3, IdentityDecision.ProbableMatch, ReasonCodes.StrongSupportCombination)]
    public void Possible_employment_overlap_does_not_block_the_stage_three_conclusion(
        string? subjectFrom, string? subjectTo, string? profileFrom, string? profileTo, string? detail,
        int row, IdentityDecision decision, string reason)
    {
        var roles = profileFrom is null ? [] :
            new[] { new ProfileRole("經理", "宏遠投資股份有限公司", Date(profileFrom), Date(profileTo)) };
        var profile = Profile("張文華") with
        {
            DatesOfBirth = [new PartialDate(1980, 5, 20)],
            Roles = roles,
        };
        var employments = subjectFrom is null ? [] :
            new[] { new Employment("宏遠投資股份有限公司", null, Date(subjectFrom), Date(subjectTo)) };
        var result = IdentityDecisionPolicy.Decide(Subject("張文華") with { Employments = employments }, profile);

        Assert.Equal((detail, row, decision, reason),
            (result.Evidence[EvidenceGroup.Employment].Detail, result.Stage3Row, result.Decision, result.ReasonCodes[0]));
    }

    [Fact]
    public void Same_employer_in_a_common_period_is_support_and_with_full_dob_reaches_row_3()
    {
        var profile = Profile("張文華") with
        {
            DatesOfBirth = [new PartialDate(1980, 5, 20)],
            Roles = [new ProfileRole("總經理", "宏遠投資股份有限公司", new PartialDate(2015), new PartialDate(2020, 12))],
        };
        var r = IdentityDecisionPolicy.Decide(Subject("張文華") with
        { Employments = [new Employment("宏遠投資股份有限公司", "經理", new PartialDate(2018, 3), new PartialDate(2019))] }, profile);
        Assert.Equal((Exact, Strength.Medium), (r.Evidence[EvidenceGroup.Employment].Status, r.Evidence[EvidenceGroup.Employment].Strength));
        Assert.Equal((3, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));

        var undated = IdentityDecisionPolicy.Decide(Subject("張文華") with
        { Employments = [new Employment("宏遠投資股份有限公司", null, null, null)] }, profile);
        Assert.Equal("SAME_ORGANIZATION_NO_COMMON_PERIOD", undated.Evidence[EvidenceGroup.Employment].Detail);
        Assert.False(undated.Evidence[EvidenceGroup.Employment].IsSupport);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("個人", false)]
    [InlineData("自然人", false)]
    [InlineData("Individual", false)]
    [InlineData(" natural person ", false)]
    [InlineData("PERSON", false)]
    [InlineData("個人戶", false)]
    [InlineData("自然人客戶", false)]
    [InlineData("非自然人", true)]
    [InlineData("非個人", true)]
    [InlineData("非 自然人", true)]
    [InlineData("非　個人", true)]
    [InlineData("法人（非屬自然人）", true)]
    [InlineData("自然人以外之法人", true)]
    [InlineData("Non-individual", true)]
    [InlineData("Juridical Person", true)]
    [InlineData("Juristic Person", true)]
    [InlineData("財團法人", true)]
    [InlineData("Legal Person", true)]
    [InlineData("境內个人", false)]
    [InlineData("本國個人", false)]
    [InlineData("NATURAL PERSON (INDIVIDUAL)", false)]
    [InlineData("外國自然人", false)]
    [InlineData("Person", false)]
    [InlineData("Natural Person", false)]
    [InlineData("Individual Customer", false)]
    [InlineData("Foreign Individual", false)]
    [InlineData("法人", true)]
    [InlineData("Company", true)]
    // A closed vocabulary: anything outside it is no natural person, however it is worded.
    [InlineData("Single Person Corporation", true)]
    [InlineData("Incorporated Person", true)]
    [InlineData("One Person Company", true)]
    [InlineData("個人工作室", true)]
    [InlineData("個人獨資", true)]
    [InlineData("個體戶", true)]
    [InlineData("Person X", true)]
    // A symbol is no separator: it must be part of an allowed word.
    [InlineData("¬Individual", true)]
    [InlineData("≠ 個人", true)]
    [InlineData("~Individual", true)]
    [InlineData("!個人", true)]
    // 非居民 is one allowed word, non only before resident; sole and KYC are allowed, an unknown word is not.
    [InlineData("非居民個人", false)]
    [InlineData("Non-resident Individual", false)]
    [InlineData("Individual (non-resident)", false)]
    [InlineData("外籍自然人", false)]
    [InlineData("高資產自然人", false)]
    [InlineData("本行個人戶", false)]
    [InlineData("Sole Individual", false)]
    [InlineData("Natural Person (KYC)", false)]
    [InlineData("Non Person", true)]
    [InlineData("Sole Proprietorship", true)]
    [InlineData("Sole Trader", true)]
    [InlineData("Non-resident Company", true)]
    public void Party_type_decides_between_person_and_entity(string? partyType, bool entity) =>
        Assert.Equal(entity, (Subject("張文華") with { PartyType = partyType }).IsEntity);

    [Fact]
    public void Relative_and_related_company_named_on_both_sides_are_support()
    {
        var profile = Profile("張文華") with
        {
            Relationships = [new ProfileRelationship("2", "許雅婷", "Wife"), new ProfileRelationship("3", "宏遠投資股份有限公司", "Shareholder", IsEntity: true)],
        };
        var r = IdentityDecisionPolicy.Decide(Subject("張文華") with
        { Relatives = [new Relative("許雅婷", "配偶"), new Relative("宏遠投資股份有限公司", "Shareholder", IsEntity: true)] }, profile);
        Assert.Equal(Strength.Medium, r.Evidence[EvidenceGroup.Relationship].Strength);
        Assert.Equal(Strength.Low, r.Evidence[EvidenceGroup.CompanyAssociation].Strength);
        Assert.Equal(5, r.Stage3Row); // no full DOB on the Profile: support without the strong combination

        var otherRelation = IdentityDecisionPolicy.Decide(Subject("張文華") with { Relatives = [new Relative("許雅婷", "母親")] }, profile);
        Assert.Equal(Uncertain, otherRelation.Evidence[EvidenceGroup.Relationship].Status);

        // The detail names the relative that matched, not the first one listed.
        var second = IdentityDecisionPolicy.Decide(Subject("張文華") with
        { Relatives = [new Relative("王大同", "父親"), new Relative("許雅婷", "配偶")] }, profile);
        Assert.Equal("SAME_NAMED_RELATIVE:SPOUSE", second.Evidence[EvidenceGroup.Relationship].Detail);
    }

    [Fact]
    public void Structured_taiwan_address_matches_across_old_names_and_full_width_digits()
    {
        Assert.Equal(TaiwanAddresses.Key("242台北縣新莊市中平里１２鄰中華路３５巷８號３樓"), TaiwanAddresses.Key("新北市新莊區中華路35巷8號3樓"));
        Assert.NotEqual(TaiwanAddresses.Key("新北市新莊區中華路35巷8號"), TaiwanAddresses.Key("新北市新莊區中華路35巷10號"));
        Assert.Null(TaiwanAddresses.Key("Thôn Example, Xã An Hòa"));
    }

    [Fact]
    public void Same_address_without_periods_is_never_support_and_a_different_one_is_a_soft_difference()
    {
        var subject = Subject("張文華") with { Addresses = [new Address("永久地址", "新北市新莊區中華路35巷8號3樓", null, "TW")] };
        var same = IdentityDecisionPolicy.Decide(subject, Profile("張文華") with
        { AddressCountries = ["TW"], AddressLines = ["台北縣新莊市中華路３５巷８號３樓"] });
        Assert.Equal((Uncertain, "SAME_ADDRESS_NO_PERIOD"), (same.Evidence[EvidenceGroup.Address].Status, same.Evidence[EvidenceGroup.Address].Detail));
        Assert.Equal(6, same.Stage3Row);

        var other = IdentityDecisionPolicy.Decide(subject, Profile("張文華") with
        { AddressCountries = ["TW"], AddressLines = ["臺北市大安區信義路四段1號"] });
        Assert.Equal((Uncertain, "SOFT_DIFFERENCE（Jaccard 0.04，DISSIMILAR）"),
            (other.Evidence[EvidenceGroup.Address].Status, other.Evidence[EvidenceGroup.Address].Detail));

        // Another house number on the same lane: a different structured key, but most of the text is shared.
        var near = IdentityDecisionPolicy.Decide(subject, Profile("張文華") with
        { AddressCountries = ["TW"], AddressLines = ["新北市新莊區中華路35巷10號3樓"] });
        Assert.Equal((Uncertain, "SOFT_DIFFERENCE（Jaccard 0.72，SIMILAR）"),
            (near.Evidence[EvidenceGroup.Address].Status, near.Evidence[EvidenceGroup.Address].Detail));
    }

    [Fact]
    public void Pending_hard_conflicts_fire_but_keep_the_pair_in_review()
    {
        // Born 1980-05-20: 16 when named director in 1997 (adulthood was 20 then), so the role is impossible but the age is not.
        var role = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華") with
        { Roles = [new ProfileRole("董事", "宏遠投資股份有限公司", new PartialDate(1997, 1))] });
        Assert.Equal((ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review), (role.HardConflict, role.Decision));
        Assert.True(HardConflictGate.Before(new PartialDate(1980, 4), new PartialDate(1980, 5, 20)));
    }

    // The customer is born 1980-05-20. TW_NATIONAL_ID implies Taiwan when the country is absent.
    [Theory]
    [InlineData("death 1970, customer born 1980", IdentityDecision.NoMatch, ReasonCodes.DeathBeforeCustomerBirth, null)]
    [InlineData("death exactly two years before birth", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("death two years and one day before birth", IdentityDecision.NoMatch, ReasonCodes.DeathBeforeCustomerBirth, null)]
    [InlineData("death year and birth year one apart", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("death year and birth year two apart", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("death year and birth year three apart", IdentityDecision.NoMatch, ReasonCodes.DeathBeforeCustomerBirth, null)]
    [InlineData("death in the birth year, year only", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("death in the birth month, day missing", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("death before account opening, after birth", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("death before birth, entity subject", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("death before birth, unparseable Profile value", IdentityDecision.Review, ReasonCodes.DeathBeforeCustomerBirth, null)]
    [InlineData("death before the Profile's own birth date", IdentityDecision.Review, ReasonCodes.DeathBeforeCustomerBirth, null)]
    [InlineData("death before birth, Profile marked not deceased", IdentityDecision.Review, ReasonCodes.DeathBeforeCustomerBirth, null)]
    [InlineData("death before birth, scattered Profile DOBs", IdentityDecision.Review, ReasonCodes.DeathBeforeCustomerBirth, null)]
    [InlineData("customer born in the death year, year only", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("national IDs differ", IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict, null)]
    [InlineData("national IDs differ, no customer DOB", IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict, null)]
    [InlineData("national IDs differ, full DOB agrees", IdentityDecision.Review, ReasonCodes.NationalIdConflict, null)]
    [InlineData("national IDs differ, DOB conflicts first", IdentityDecision.NoMatch, ReasonCodes.DobConflict, null)]
    [InlineData("Profile national ID masked", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("masked Profile national ID beside a different one", IdentityDecision.Review, null, Stage3Rows.Conflict)]
    [InlineData("customer national ID masked", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("Profile national ID a placeholder", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("national IDs shorter than four", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("Profile national ID one repeated character", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("passport numbers differ", IdentityDecision.Review, null, Stage3Rows.Conflict)]
    [InlineData("national IDs differ, customer country missing", IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict, null)]
    [InlineData("national IDs differ, Profile country missing", IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict, null)]
    [InlineData("customer national ID stated another country", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("Profile national ID stated another country", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("customer national ID wrong check digit", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("Profile national ID wrong check digit", IdentityDecision.Review, null, Stage3Rows.NoSupport)]
    [InlineData("mistyped Profile national ID beside a different valid one", IdentityDecision.Review, null, Stage3Rows.Conflict)]
    [InlineData("national IDs differ, entity subject", IdentityDecision.Review, null, Stage3Rows.Conflict)]
    public void Death_before_birth_and_a_different_national_id_conclude_no_match(string variant, IdentityDecision decision, string? hardConflict, int? row)
    {
        var id = new Document("TW_NATIONAL_ID", "A123456789", "TW");
        var other = id with { Number = "A124556788" }; // valid, exactly three different positions
        var s = Subject("張文華");
        var p = Profile("張文華");
        (s, p) = variant switch
        {
            "death 1970, customer born 1980" => (s, p with { DateOfDeath = new PartialDate(1970) }),
            "death exactly two years before birth" => (s, p with { DateOfDeath = new PartialDate(1978, 5, 20) }),
            "death two years and one day before birth" => (s, p with { DateOfDeath = new PartialDate(1978, 5, 19) }),
            "death year and birth year one apart" => (s with { DateOfBirth = new PartialDate(1980) }, p with { DateOfDeath = new PartialDate(1979) }),
            "death year and birth year two apart" => (s with { DateOfBirth = new PartialDate(1980) }, p with { DateOfDeath = new PartialDate(1978) }),
            "death year and birth year three apart" => (s with { DateOfBirth = new PartialDate(1980) }, p with { DateOfDeath = new PartialDate(1977) }),
            "death in the birth year, year only" => (s, p with { DateOfDeath = new PartialDate(1980) }),
            "death in the birth month, day missing" => (s, p with { DateOfDeath = new PartialDate(1980, 5) }),
            "death before account opening, after birth" => (s with { AccountOpenedOn = new PartialDate(2020, 1, 1) }, p with { DateOfDeath = new PartialDate(2010, 1, 1) }),
            "death before birth, entity subject" => (s with { PartyType = "法人" }, p with { DateOfDeath = new PartialDate(1970) }),
            "death before birth, unparseable Profile value" => (s, p with { DateOfDeath = new PartialDate(1970), Findings = [Findings.Unparseable + ":Date of Birth"] }),
            "death before the Profile's own birth date" => (s, p with { DateOfDeath = new PartialDate(1970), DatesOfBirth = [new PartialDate(1980)] }),
            "death before birth, Profile marked not deceased" => (s, p with { DateOfDeath = new PartialDate(1970), Deceased = false }),
            "death before birth, scattered Profile DOBs" => (s, p with { DateOfDeath = new PartialDate(1970), DatesOfBirth = [new PartialDate(1950), new PartialDate(1960)] }),
            "customer born in the death year, year only" => (s with { DateOfBirth = new PartialDate(1980) }, p with { DateOfDeath = new PartialDate(1980, 3, 1) }),
            "national IDs differ" => (s with { Document = id }, p with { Documents = [other] }),
            "national IDs differ, no customer DOB" => (s with { Document = id, DateOfBirth = null }, p with { Documents = [other] }),
            "national IDs differ, full DOB agrees" => (s with { Document = id }, p with { Documents = [other], DatesOfBirth = [new PartialDate(1980, 5, 20)] }),
            "national IDs differ, DOB conflicts first" => (s with { Document = id }, p with { Documents = [other], DatesOfBirth = [new PartialDate(1960)] }),
            "Profile national ID masked" => (s with { Document = id }, p with { Documents = [id with { Number = "A123***89" }] }),
            "masked Profile national ID beside a different one" => (s with { Document = id }, p with { Documents = [other, id with { Number = "A123***89" }] }),
            "customer national ID masked" => (s with { Document = id with { Number = "A123***89" } }, p with { Documents = [other] }),
            "Profile national ID a placeholder" => (s with { Document = id }, p with { Documents = [id with { Number = "N/A" }] }),
            "national IDs shorter than four" => (s with { Document = id with { Number = "A12" } }, p with { Documents = [id with { Number = "B23" }] }),
            "Profile national ID one repeated character" => (s with { Document = id }, p with { Documents = [id with { Number = "111111111" }] }),
            "passport numbers differ" => (s with { Document = new Document("PASSPORT", "P00123456", "TW") }, p with { Documents = [new Document("PASSPORT", "P00654321", "TW")] }),
            "national IDs differ, customer country missing" => (s with { Document = id with { IssuingCountry = null } }, p with { Documents = [other] }),
            "national IDs differ, Profile country missing" => (s with { Document = id }, p with { Documents = [other with { IssuingCountry = null }] }),
            "customer national ID stated another country" => (s with { Document = id with { IssuingCountry = "JP" } }, p with { Documents = [other] }),
            "Profile national ID stated another country" => (s with { Document = id }, p with { Documents = [other with { IssuingCountry = "JP" }] }),
            "customer national ID wrong check digit" => (s with { Document = id with { Number = "A123456788" } }, p with { Documents = [other] }),
            "Profile national ID wrong check digit" => (s with { Document = id }, p with { Documents = [id with { Number = "A123456788" }] }),
            "mistyped Profile national ID beside a different valid one" => (s with { Document = id }, p with { Documents = [other, id with { Number = "A123456788" }] }),
            "national IDs differ, entity subject" => (s with { Document = id, PartyType = "法人" }, p with { Documents = [other] }),
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, null),
        };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((decision, hardConflict, row), (r.Decision, r.HardConflict, r.Stage3Row));
        var downgraded = variant is "national IDs differ, full DOB agrees" or "death before birth, unparseable Profile value" or
            "death before the Profile's own birth date" or "death before birth, Profile marked not deceased" or "death before birth, scattered Profile DOBs";
        if (hardConflict is not null) Assert.Equal(downgraded ? [hardConflict, ReasonCodes.SourceQualityDowngrade] : [hardConflict], r.ReasonCodes);
        if (hardConflict == ReasonCodes.NationalIdConflict)
            Assert.Equal((Direction.Conflict, ReasonCodes.NationalIdConflict), (r.Evidence[EvidenceGroup.Document].Direction, r.Evidence[EvidenceGroup.Document].Detail));
        if (row == Stage3Rows.Conflict) Assert.Equal(ReasonCodes.DocumentIdentityConflict, r.ReasonCodes[0]);
        Assert.DoesNotContain(r.ReasonCodes, c => c == ReasonCodes.DocumentIdentityConflict && hardConflict == ReasonCodes.NationalIdConflict);
    }

    [Theory]
    [InlineData("A123656789")]
    [InlineData("A128456789")]
    [InlineData("A123406789")]
    [InlineData("A123456289")]
    [InlineData("M123456789")]
    [InlineData("A123456798")]
    [InlineData("A129456783")]
    [InlineData("B123456780")]
    public void Valid_national_IDs_with_one_or_two_differences_stay_a_pending_document_conflict(string other)
    {
        Assert.True(TaiwanIds.IsNationalId(other));
        var result = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId },
            Profile("張文華") with { Documents = [NationalId with { Number = other }] });
        Assert.Equal((IdentityDecision.Review, null, Stage3Rows.Conflict), (result.Decision, result.HardConflict, result.Stage3Row));
        Assert.Equal([ReasonCodes.DocumentIdentityConflict], result.ReasonCodes);
    }

    [Theory]
    [InlineData(false, "B123456780", "Ａ１２３４５６７８９")]
    [InlineData(true, "B123456780", "Ａ１２３４５６７８９")]
    [InlineData(false, "A124556788", "a123456789.")]
    [InlineData(true, "A124556788", "a123456789.")]
    public void Customer_national_ID_in_another_Profile_field_prevents_a_conflict_but_is_not_document_support(bool inOtherIdentifiers, string other, string alternateKey)
    {
        var profile = Profile("張文華") with { Documents = [NationalId with { Number = other }] };
        profile = inOtherIdentifiers
            ? profile with { OtherIdentifiers = [new("National ID", alternateKey)] }
            : profile with { Documents = [.. profile.Documents!, new("ID CARD", alternateKey, "TW")] };
        var subject = Subject("張文華") with { Document = NationalId };
        var result = IdentityDecisionPolicy.Decide(subject, profile);
        Assert.Equal((IdentityDecision.Review, null, Stage3Rows.NoSupport), (result.Decision, result.HardConflict, result.Stage3Row));
        Assert.Equal((Uncertain, Direction.Neutral, Strength.None),
            (result.Evidence[EvidenceGroup.Document].Status, result.Evidence[EvidenceGroup.Document].Direction, result.Evidence[EvidenceGroup.Document].Strength));
        Assert.DoesNotContain(IdentityDecisionPolicy.Contrast(result, subject, profile, []),
            c => c is { Field: EvidenceGroup.Document, Assumption: Assumption.Conflict });
    }

    [Theory]
    [InlineData("two distinct far Profile IDs", ReasonCodes.NationalIdConflict, null)]
    [InlineData("two distinct close Profile IDs", null, Stage3Rows.Conflict)]
    [InlineData("two Profile IDs, one equal", null, null)]
    [InlineData("Profile gender digit disagrees", ReasonCodes.NationalIdConflict, null)]
    [InlineData("Profile gender digit disagrees on a close ID", null, Stage3Rows.Conflict)]
    [InlineData("customer gender digit disagrees", ReasonCodes.NationalIdConflict, null)]
    [InlineData("customer gender digit disagrees, Profile has no ID", null, null)]
    public void Contradictory_national_ID_data_is_held_for_review(string variant, string? hard, int? row)
    {
        var subject = Subject("張文華") with { Document = NationalId };
        var profile = Profile("張文華");
        var far = NationalId with { Number = "A124556788" };
        (subject, profile) = variant switch
        {
            "two distinct far Profile IDs" => (subject, profile with { Documents = [far, NationalId with { Number = "C156456782" }] }),
            "two distinct close Profile IDs" => (subject, profile with { Documents = [NationalId with { Number = "B123456780" }, NationalId with { Number = "C123456781" }] }),
            "two Profile IDs, one equal" => (subject, profile with { Documents = [far, NationalId] }),
            "Profile gender digit disagrees" => (subject, profile with { Documents = [NationalId with { Number = "A224456785" }] }),
            "Profile gender digit disagrees on a close ID" => (subject, profile with { Documents = [NationalId with { Number = "A223456781" }] }),
            "customer gender digit disagrees" => (subject with { Document = NationalId with { Number = "A224456785" } }, profile with { Documents = [NationalId] }),
            "customer gender digit disagrees, Profile has no ID" => (subject with { Document = NationalId with { Number = "A224456785" } }, profile),
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, null),
        };
        var result = IdentityDecisionPolicy.Decide(subject, profile);
        Assert.Equal((IdentityDecision.Review, hard, row), (result.Decision, result.HardConflict, result.Stage3Row));
        Assert.Equal(hard is not null ? [hard, ReasonCodes.SourceQualityDowngrade]
            : row is not null ? [ReasonCodes.DocumentIdentityConflict, ReasonCodes.SourceQualityDowngrade]
            : new[] { ReasonCodes.SourceQualityDowngrade }, result.ReasonCodes);
    }

    [Theory]
    [InlineData("A124556788#")]
    [InlineData("AC12345678")]
    [InlineData("A800000014")]
    [InlineData("A900000016")]
    public void Mask_stripped_by_the_loose_key_or_non_citizen_number_is_missing_as_a_national_ID(string number)
    {
        var profile = Profile("張文華") with { Documents = [NationalId with { Number = number }] };
        var result = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId }, profile);
        Assert.Equal((IdentityDecision.Review, null, ProfileMissing),
            (result.Decision, result.HardConflict, result.Evidence[EvidenceGroup.Document].Status));
    }

    [Fact]
    public void Non_person_profile_stays_in_review()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華") with { RecordType = "Entity" });
        Assert.Equal((IdentityDecision.Review, (int?)null), (r.Decision, r.Stage3Row));
        Assert.Equal([ReasonCodes.NonPersonSubjectReview], r.ReasonCodes);
    }

    [Theory]
    [InlineData("張文華（45歲）涉嫌詐欺", 45)]
    [InlineData("負責人張文華今年46歲。", 46)]
    [InlineData("47歲的張文華遭起訴", 47)]
    public void Stated_age_is_read_next_to_the_name(string text, int expected) =>
        Assert.Equal(expected, StatedAges.FindStatedAge(text, ["張文華"]));

    [Fact]
    public void Stated_age_of_someone_else_or_in_another_sentence_is_ignored()
    {
        Assert.Null(StatedAges.FindStatedAge("王姓男子（52歲）與張文華合作", ["張文華"]));
        Assert.Null(StatedAges.FindStatedAge("張文華遭起訴。另一名被告45歲。", ["張文華"]));
    }

    [Fact]
    public void Stated_age_within_two_years_is_compatible_and_never_support()
    {
        // Born 1980-05-20; on 2026-03-01 the subject is 45. Stated 47 → difference 2, compatible.
        var r = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華"), News("張文華（47歲）涉嫌詐欺。"));
        var age = r.Evidence[EvidenceGroup.StatedAge];
        Assert.Equal(ReasonCodes.AgeCompatibleAtReport, age.Detail);
        Assert.False(age.IsSupport);
        Assert.Equal(6, r.Stage3Row); // nothing else agrees: compatibility adds no support
        Assert.Contains("推算 45 歲", age.Note, StringComparison.Ordinal);
    }

    // Born 1980-05-20 and stated 48: the subject turns 46 on the 2026 birthday, which brings the difference within two years.
    [Theory]
    [InlineData(19, 45, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData(20, 46, ReasonCodes.AgeCompatibleAtReport)]
    public void Stated_age_counts_a_birthday_on_the_report_date(int day, int age, string detail)
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華"), News("張文華（48歲）涉嫌詐欺。", new PartialDate(2026, 5, day)));
        Assert.Equal(detail, r.Evidence[EvidenceGroup.StatedAge].Detail);
        Assert.Contains($"推算 {age} 歲", r.Evidence[EvidenceGroup.StatedAge].Note, StringComparison.Ordinal);
    }

    // Stated 48 on 2026-03-01 (the subject is 45): more than two years off. Without a Profile DOB it is the validated hard
    // conflict STATED_DOB_CONFLICT (user, 2026-11-27); with a Profile DOB agreeing within two years the news may be about
    // someone else, so it stays the conflict of row 1, REVIEW.
    [Theory]
    [InlineData(0, ReasonCodes.StatedDobConflict, null, IdentityDecision.NoMatch)]
    [InlineData(19810101, null, 1, IdentityDecision.Review)]
    public void Stated_age_beyond_two_years_concludes_no_match_unless_the_profile_has_a_dob_of_its_own(int profileDob, string? hard, int? row, IdentityDecision decision)
    {
        var profile = profileDob == 0 ? Profile("張文華") : Profile("張文華") with { DatesOfBirth = [new PartialDate(profileDob / 10000, profileDob / 100 % 100, profileDob % 100)] };
        var r = IdentityDecisionPolicy.Decide(Subject("張文華"), profile, News("張文華（48歲）涉嫌詐欺。"));
        Assert.Equal((ComparisonStatus.Conflict, ReasonCodes.AgeDifferenceAtReport), (r.Evidence[EvidenceGroup.StatedAge].Status, r.Evidence[EvidenceGroup.StatedAge].Detail));
        Assert.Equal((hard, row, decision), (r.HardConflict, r.Stage3Row, r.Decision));
    }

    // No Profile DOB. Every age read in every item counts, in any order: a far one, certain or not, is the conflict of row 1;
    // a compatible one anywhere, certain or not, keeps the pair open; STATED_DOB_CONFLICT needs a certain far age and no
    // compatible one. An age before a name that is not a whole mention (張文華明, 張文華表示) is uncertain. Full-width digits
    // read as half-width. Customer DOB, every item's publication date, news items (| between items) → stated age detail
    // (null: none), hard conflict, row, decision.
    [Theory]
    [InlineData("1980-05-20", "2026-03-01", "張文華（４５歲）涉嫌詐欺。|張文華（30歲）否認。", ReasonCodes.AgeDifferenceAtReport, null, 1, IdentityDecision.Review)]
    [InlineData("1980-05-20", "2026-03-01", "張文華（３０歲）涉嫌詐欺。", ReasonCodes.AgeDifferenceAtReport, ReasonCodes.StatedDobConflict, null, IdentityDecision.NoMatch)]
    [InlineData("1980-05-20", "2025-06-01", "45歲的張文華表示不知情。|張文華（30歲）否認。", ReasonCodes.AgeDifferenceAtReport, null, 1, IdentityDecision.Review)]
    [InlineData("1960-01-01", "2026-03-01", "主嫌張文華與25歲的張文華明遭起訴。", ReasonCodes.AgeDifferenceAtReport, null, 1, IdentityDecision.Review)]
    [InlineData("1960-01-01", "2026-03-01", "25歲的張文華表示不知情。", ReasonCodes.AgeDifferenceAtReport, null, 1, IdentityDecision.Review)]
    [InlineData("1960-01-01", "2026-03-01", "25歲的張文華遭起訴。", ReasonCodes.AgeDifferenceAtReport, ReasonCodes.StatedDobConflict, null, IdentityDecision.NoMatch)]
    [InlineData("1965-06-01", "2026-03-01", "主嫌張文華與25歲的張文華明遭起訴。張文華（60歲）稱不知情。", ReasonCodes.AgeDifferenceAtReport, null, 1, IdentityDecision.Review)]
    [InlineData("1965-06-01", "2026-03-01", "張文華（60歲）稱不知情。主嫌張文華與25歲的張文華明遭起訴。", ReasonCodes.AgeDifferenceAtReport, null, 1, IdentityDecision.Review)]
    [InlineData("1960-01-01", "2026-03-01", "主嫌張文華與25歲的張文華明遭起訴。張文華（25歲）稱不知情。", ReasonCodes.AgeDifferenceAtReport, ReasonCodes.StatedDobConflict, null, IdentityDecision.NoMatch)]
    [InlineData("1980-05-20", "2026-03-01", "25歲的張文華明。張文華（30歲）。", ReasonCodes.AgeDifferenceAtReport, ReasonCodes.StatedDobConflict, null, IdentityDecision.NoMatch)]
    // A digit run mixing scripts (3 and U+0665) is no age: nothing to compare, nothing concludes.
    [InlineData("1980-05-20", "2026-03-01", "王大同、張文華分別為44歲、3٥歲。", null, null, 6, IdentityDecision.Review)]
    // The English age-before-name form is uncertain when the name continues: it blocks, never concludes.
    [InlineData("1980-05-20", "2026-03-01", "25-year-old 張文華明。", ReasonCodes.AgeDifferenceAtReport, null, 1, IdentityDecision.Review)]
    [InlineData("1980-05-20", "2026-03-01", "25-year-old 張文華遭起訴。", ReasonCodes.AgeDifferenceAtReport, ReasonCodes.StatedDobConflict, null, IdentityDecision.NoMatch)]
    public void Stated_ages_across_items_and_name_boundaries(string dob, string on, string items, string? age, string? hard, int? row, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華", PartialDate.Parse(dob)), Profile("張文華"), [.. items.Split('|').Select(t => News(t, PartialDate.Parse(on)))]);
        Assert.Equal(age, r.Evidence.GetValueOrDefault(EvidenceGroup.StatedAge)?.Detail);
        Assert.Equal((hard, row, decision), (r.HardConflict, r.Stage3Row, r.Decision));
        Assert.DoesNotContain($"{Findings.Unparseable}:statedAge", r.Findings ?? []);
    }

    // The review cases of change 131: customer 張文華 born 1980-05-20, one item dated 2026-03-01 (the customer is 45), no
    // Profile DOB; decided without a document and with the same valid national ID on both sides. The outcome does not
    // depend on the order of the ages nor of the Profile's name forms. Names (| between forms), text (VS: U+FE00, SD: the
    // last digit U+1D7DD) → decision without, with the document.
    [Theory]
    [InlineData("張文華", "45歲的張文華明。歐陽張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]                // a
    [InlineData("張文華", "25歲的張文華明。歐陽張文華（45歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]                // b
    [InlineData("張文華", "45歲的張文華明。王大同、歐陽張文華分別為44歲、25歲。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]  // c: 歐陽張文華's 25 is uncertain: it blocks
    [InlineData("張文華", "45歲的張文華明。25歲的張文華VS明。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]                   // d
    [InlineData("張文華", "45歲的張文華明。王大同、張文華分別為44歲、3SD歲。", IdentityDecision.Review, IdentityDecision.Match)]             // e
    [InlineData("張文華|李小明", "李小明（45歲），張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]              // f
    [InlineData("李小明|張文華", "李小明（45歲），張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "25歲的張文華明。張文華（45歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]                    // an uncertain far age blocks
    [InlineData("張文華", "45歲的張文華明。張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]                    // an uncertain compatible age holds open
    // Whole on the left: the start, a role word or a safe preceder; another ideograph before the name makes the age uncertain.
    [InlineData("張文華", "張文華（時年30歲）。歐陽張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "歐陽張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "被告張文華（30歲）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "張文華（30歲）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "與張文華（30歲）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "據報張文華、王大同分別為30歲、40歲。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    // Every 分別 statement of a sentence, in either order and whatever separates them.
    [InlineData("張文華", "王大同、張文華分別為44歲、30歲. 王大同、張文華分別為44歲、45歲.", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "王大同、張文華分別為44歲、45歲. 王大同、張文華分別為44歲、30歲.", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "王大同、張文華分別為44歲、30歲, 王大同、張文華分別為44歲、45歲", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "王大同、張文華分別為44歲、45歲, 王大同、張文華分別為44歲、30歲", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    // Two ages around one mention: both are read.
    [InlineData("張文華", "30歲的張文華（45歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "45歲的張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    // A stated birth date takes the same left-side rule (1995 and 民國84 are far from 1980): next to a mention that is not
    // whole it blocks and never concludes, in every form the reader takes (bracket, comma, space).
    [InlineData("張文華", "歐陽張文華（1995年3月1日生）涉嫌詐欺。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "歐陽張文華，民國84年3月1日出生。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "歐陽張文華 1995年生 涉嫌詐欺。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "被告張文華（1995年3月1日生）涉嫌詐欺。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "張文華，民國84年3月1日出生。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "張文華 1995年生 涉嫌詐欺。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    // A compatible value of either kind, certain or not, holds a far value of either kind open.
    [InlineData("張文華", "歐陽張文華（45歲）。被告張文華（1995年3月1日生）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "被告張文華（30歲）。被告張文華，民國69年出生。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    // A name form and the text meet through the reading fold: an alias written with a compatibility ideograph (李 as U+F9E1)
    // or in full-width letters on either side still states the far age, which blocks the direct MATCH.
    [InlineData("張文華|李小明", "\U0000F9E1小明（30歲）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華|\U0000F9E1小明", "李小明（30歲）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華|Chang Wen-hua", "Ｃｈａｎｇ Ｗｅｎ-ｈｕａ, aged 30, was indicted.", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    public void Stated_ages_decide_the_same_whatever_their_order(string names, string text, IdentityDecision without, IdentityDecision with)
    {
        text = text.Replace("VS", char.ConvertFromUtf32(0xFE00), StringComparison.Ordinal).Replace("SD", char.ConvertFromUtf32(0x1D7DD), StringComparison.Ordinal);
        var p = Profile(names.Split('|'));
        var s = Subject("張文華", new PartialDate(1980, 5, 20));
        IReadOnlyList<NewsItem> news = [News(text, new PartialDate(2026, 3, 1))];
        Assert.Equal(without, IdentityDecisionPolicy.Decide(s, p, news).Decision);
        Assert.Equal(with, IdentityDecisionPolicy.Decide(s with { Document = NationalId }, p with { Documents = [new("TW_NATIONAL_ID", "A123456789", "TW")] }, news).Decision);
    }

    // More name forms than the age search covers (100): which forms are searched depends on their order, so the ages never
    // conclude; they still block. 101 forms, 李小明 (whose compatible 45 would hold the pair open) second or last.
    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void With_more_name_forms_than_the_search_covers_ages_never_conclude(int at)
    {
        var names = new List<string> { "張文華" };
        names.AddRange(Enumerable.Range(0, 99).Select(i => $"甲乙{i:D2}"));
        names.Insert(at, "李小明");
        var s = Subject("張文華", new PartialDate(1980, 5, 20));
        IReadOnlyList<NewsItem> news = [News("張文華（30歲）。李小明（45歲）。", new PartialDate(2026, 3, 1))];
        Assert.Equal(101, names.Count);
        Assert.Equal(IdentityDecision.Review, IdentityDecisionPolicy.Decide(s, Profile([.. names]), news).Decision);
        Assert.Equal(IdentityDecision.ProbableMatch,
            IdentityDecisionPolicy.Decide(s with { Document = NationalId }, Profile([.. names]) with { Documents = [new("TW_NATIONAL_ID", "A123456789", "TW")] }, news).Decision);
    }

    // The birth-date reader searches 20 name forms: with 21, a far birth date or age never concludes, as 李小明's compatible
    // 1980 may stand unread next to a form beyond them; it still blocks.
    [Theory]
    [InlineData("張文華（1995年3月1日生）。李小明（1980年生）。")]
    [InlineData("張文華（30歲）。李小明（1980年生）。")]
    public void With_more_name_forms_than_the_birth_date_search_covers_nothing_concludes(string text)
    {
        var names = new List<string> { "張文華" };
        names.AddRange(Enumerable.Range(0, 19).Select(i => $"甲乙{(char)('丙' + i)}")); // full forms, so every reader reads them
        names.Add("李小明");
        var s = Subject("張文華", new PartialDate(1980, 5, 20));
        IReadOnlyList<NewsItem> news = [News(text, new PartialDate(2026, 3, 1))];
        Assert.Equal(21, names.Count);
        Assert.Equal(IdentityDecision.Review, IdentityDecisionPolicy.Decide(s, Profile([.. names]), news).Decision);
        Assert.Equal(IdentityDecision.ProbableMatch,
            IdentityDecisionPolicy.Decide(s with { Document = NationalId }, Profile([.. names]) with { Documents = [new("TW_NATIONAL_ID", "A123456789", "TW")] }, news).Decision);
    }

    // A name that may continue past the mention: a surname (但) or a given-name end (為) before it, a name separator (·, ‧)
    // or a hyphen on either side. The value is uncertain: it blocks, never concludes. The customer bears the Profile's name,
    // born 1980-05-20; the item is dated 2026-03-01 (30 and 1995 are far). Name, text → decision without, with the document.
    [Theory]
    [InlineData("馬太郎", "姓名：但馬太郎（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "王有為張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "姓名：阿里·張文華（1995年生）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "姓名：阿里‧張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "阿里-張文華（30歲）。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "30歲的張文華·阿里。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "30歲的張文華-阿里。", IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    // Whole mentions still conclude.
    [InlineData("馬太郎", "姓名：馬太郎（30歲）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "被告張文華（30歲）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    [InlineData("張文華", "姓名：張文華（1995年生）。", IdentityDecision.NoMatch, IdentityDecision.ProbableMatch)]
    public void A_name_that_may_continue_past_the_mention_never_concludes(string name, string text, IdentityDecision without, IdentityDecision with)
    {
        var p = Profile(name);
        var s = Subject(name, new PartialDate(1980, 5, 20));
        IReadOnlyList<NewsItem> news = [News(text, new PartialDate(2026, 3, 1))];
        Assert.Equal(without, IdentityDecisionPolicy.Decide(s, p, news).Decision);
        Assert.Equal(with, IdentityDecisionPolicy.Decide(s with { Document = NationalId }, p with { Documents = [new("TW_NATIONAL_ID", "A123456789", "TW")] }, news).Decision);
    }

    // A reader that stops at a bound may leave a compatible value unread, so nothing concludes; a far value read still
    // blocks. (a) 201 mentions of the name in one item, beyond the 200 the identifier reader reads per form; (b) 21 birth
    // dates, beyond the 20 identifiers it keeps. The compatible 1980 last, then first. Customer 張文華 born 1980-05-20;
    // case → decision without, with the document (a scattered set of news dates is neutral, so (b) with 1980 read is MATCH).
    [Theory]
    [InlineData("a", false, IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("a", true, IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("b", false, IdentityDecision.Review, IdentityDecision.ProbableMatch)]
    [InlineData("b", true, IdentityDecision.Review, IdentityDecision.Match)]
    public void A_read_stopped_at_a_bound_never_concludes(string bound, bool compatibleFirst, IdentityDecision without, IdentityDecision with)
    {
        List<string> far = bound == "a"
            ? ["張文華（30歲）。", .. Enumerable.Repeat("張文華。", 199)]
            : [.. Enumerable.Range(1950, 20).Select(y => $"張文華（{y}年生）。")];
        List<string> parts = compatibleFirst ? ["張文華（1980年生）。", .. far] : [.. far, "張文華（1980年生）。"];
        var p = Profile("張文華");
        var s = Subject("張文華", new PartialDate(1980, 5, 20));
        IReadOnlyList<NewsItem> news = [News(string.Concat(parts), new PartialDate(2026, 3, 1))];
        Assert.Equal(without, IdentityDecisionPolicy.Decide(s, p, news).Decision);
        Assert.Equal(with, IdentityDecisionPolicy.Decide(s with { Document = NationalId }, p with { Documents = [new("TW_NATIONAL_ID", "A123456789", "TW")] }, news).Decision);
    }

    [Fact]
    public void Stated_age_without_full_dob_is_not_comparable()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華", new PartialDate(1980)), Profile("張文華"), News("張文華（60歲）涉嫌詐欺。"));
        Assert.Equal(Uncertain, r.Evidence[EvidenceGroup.StatedAge].Status);
        Assert.Equal(6, r.Stage3Row);
    }

    // A date that is not a real date is missing with a finding: it never agrees, conflicts, supports or blocks. Each row: a
    // pair whose only identifying date is the one named, decided at 2026-12-01 → decision, hard conflict, reasons, findings.
    [Theory]
    [InlineData("customer dob 1900-01-01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("customer dob 1900", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("customer dob 2026-12-31", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "DATE_AFTER_ANALYSIS_DATE:dateOfBirth")]
    [InlineData("profile dob 1900-01-01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("profile dob 1899-12-30", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("profile dob 1900-00-00", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("profile dob 民國0年1月1日", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("profile dob 1950-01-01 (est.)", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("profile dob 2026-12-31", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "DATE_AFTER_ANALYSIS_DATE:datesOfBirth")]
    [InlineData("built dob 9999-12-31", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "UNPARSEABLE:datesOfBirth")]
    [InlineData("built dob 0001-01-01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "UNPARSEABLE:datesOfBirth")]
    [InlineData("built dob 2099-01-01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "DATE_AFTER_ANALYSIS_DATE:datesOfBirth")]
    [InlineData("role from 1900/01/01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("role from 1985/01/01 2010/01/01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "")]
    [InlineData("news on 1900-01-01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "UNPARSEABLE:publishedOn")]
    [InlineData("death on 1900-01-01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "UNPARSEABLE:dateOfDeath")]
    [InlineData("death on 2099-01-01", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "DATE_AFTER_ANALYSIS_DATE:dateOfDeath")]
    [InlineData("account opened 2026-12-31", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "DATE_AFTER_ANALYSIS_DATE:accountOpenedOn")]
    [InlineData("account opened 2026-11-30", "Review", "", "NO_NON_PREREQUISITE_SUPPORT,DEATH_BEFORE_ACCOUNT_OPENING,NO_BILATERAL_DIRECT_IDENTIFIER", "")]   // control: a real opening date
    // Ruling 6 and 17: a Profile birth date after its own death, or dates of death that differ, make the source suspect.
    [InlineData("dob after death", "Review", "FULL_DOB_CONFLICT", "FULL_DOB_CONFLICT,SOURCE_QUALITY_DOWNGRADE", "FIELD_CONFLICT:Date of Death")]
    [InlineData("deaths differ", "Review", "FULL_DOB_CONFLICT", "FULL_DOB_CONFLICT,SOURCE_QUALITY_DOWNGRADE", "")]
    public void A_date_that_is_not_a_date_is_missing_with_a_finding(string pair, string decision, string conflict, string reasons, string findings)
    {
        var born = new PartialDate(1980, 5, 20);
        var value = pair[(pair.IndexOf(' ', pair.IndexOf(' ') + 1) + 1)..];
        var s = pair.StartsWith("customer", StringComparison.Ordinal)
            ? new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, PartialDate.Parse(value), ["TW"], null, null, null, null, [], [])
            : Subject("張文華", born);
        var p = Profile("張文華");
        var news = new List<NewsItem>();
        switch (pair)
        {
            case var _ when pair.StartsWith("profile dob", StringComparison.Ordinal):
                p = p with { DatesOfBirth = PartialDate.ParseAll(value) ?? [] };
                break;
            case "built dob 9999-12-31": p = p with { DatesOfBirth = [new PartialDate(9999, 12, 31)] }; break;
            case "built dob 0001-01-01": p = p with { DatesOfBirth = [new PartialDate(1, 1, 1)] }; break;
            case "built dob 2099-01-01": p = p with { DatesOfBirth = [new PartialDate(2099, 1, 1)] }; break;
            case var _ when pair.StartsWith("role from", StringComparison.Ordinal):
                p = p with { Roles = [new ProfileRole("Director", "Sample Corp", PartialDate.Parse(value))] };
                break;
            case "news on 1900-01-01": news.Add(News("張文華（45歲）涉嫌詐欺。", new PartialDate(1900, 1, 1))); break;
            case "death on 1900-01-01": p = p with { DateOfDeath = new PartialDate(1900, 1, 1) }; break;
            case "death on 2099-01-01": p = p with { DateOfDeath = new PartialDate(2099, 1, 1) }; break;
            case "account opened 2026-12-31" or "account opened 2026-11-30":
                s = s with { AccountOpenedOn = PartialDate.Parse(value) };
                p = p with { DateOfDeath = new PartialDate(2026, 11, 15) };
                break;
            case "dob after death": p = p with { DatesOfBirth = [new PartialDate(2020, 1, 1)], DateOfDeath = new PartialDate(1990, 1, 1) }; break;
            case "deaths differ": p = p with { DatesOfBirth = [new PartialDate(1950, 1, 1)], Findings = ["AMBIGUOUS:Date of Death"] }; break;
        }
        var r = IdentityDecisionPolicy.Decide(s, p, news, new DateOnly(2026, 12, 1));
        Assert.Equal((decision, conflict, reasons, findings),
            (r.Decision.ToString(), r.HardConflict?.ToString() ?? "", string.Join(",", r.ReasonCodes), string.Join(",", r.Findings ?? [])));
    }

    [Fact]
    public void The_profiles_death_before_its_own_birth_keeps_even_an_agreeing_document_in_review()
    {
        var doc = new Document("PASSPORT", "P00123456", "TW");
        var r = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = doc },
            Profile("張文華") with { Documents = [doc], DatesOfBirth = [new(1981, 5, 20)], DateOfDeath = new(1980, 12, 1) });
        Assert.Equal(IdentityDecision.Review, r.Decision);
        Assert.Equal([ReasonCodes.SourceQualityDowngrade], r.ReasonCodes);
        Assert.Equal(["FIELD_CONFLICT:Date of Death"], r.Findings);
    }

    // Names that are not values, beside an agreeing passport: a masked name is never
    // EXACT and a non-name is missing, so the name prerequisite of a document MATCH fails; the document alone concludes
    // nothing, and nothing is NO_MATCH.
    [Theory]
    [InlineData("張華", "張○華", Partial)]
    [InlineData("張華", "張◯華", Partial)]
    [InlineData("張華", "張●華", Partial)]
    [InlineData("張○華", "張○○華", Partial)]
    [InlineData("張Ｏ華", "張O華", Partial)]
    [InlineData("張X華", "張x華", Partial)]
    [InlineData("Chang○ Wen-Hua", "Chang Wen-Hua", Partial)]
    [InlineData("UNKNOWN", "UNKNOWN", SubjectMissing)]
    [InlineData("00000000", "00000000", SubjectMissing)]
    [InlineData("N/A", "N/A", SubjectMissing)]
    [InlineData("NULL", "NULL", SubjectMissing)]
    [InlineData("A123456789", "A123456789", SubjectMissing)]
    public void A_name_that_is_not_a_value_never_lets_an_agreeing_document_match(string subject, string profile, ComparisonStatus status)
    {
        var doc = new Document("PASSPORT", "P00123456", "TW");
        var r = IdentityDecisionPolicy.Decide(Subject(subject) with { Document = doc }, Profile(profile) with { Documents = [doc] });

        Assert.Equal(status, r.Evidence[EvidenceGroup.Name].Status);
        Assert.NotEqual(IdentityDecision.Match, r.Decision);
        Assert.NotEqual(IdentityDecision.NoMatch, r.Decision);
    }

    // A role whose organisation is a placeholder: a role without its organisation is a
    // suspect role date, so the impossible age it gives is downgraded to REVIEW, never NO_MATCH. A named organisation keeps
    // the hard conflict.
    [Theory]
    [InlineData("-", IdentityDecision.Review, true)]
    [InlineData("N/A", IdentityDecision.Review, true)]
    [InlineData("無", IdentityDecision.Review, true)]
    [InlineData("不詳", IdentityDecision.Review, true)]
    [InlineData("", IdentityDecision.Review, true)]
    [InlineData("Sample Trading Co.", IdentityDecision.NoMatch, false)]
    public void A_placeholder_organisation_makes_the_role_date_suspect(string organization, IdentityDecision decision, bool downgraded)
    {
        var p = Profile("張文華", "Chang Wen-Hua") with { Roles = [new ProfileRole("Director", organization, new PartialDate(1990, 1, 1))] };

        var r = IdentityDecisionPolicy.Decide(Subject("張文華"), p);

        Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, decision, downgraded),
            (r.HardConflict, r.Decision, r.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade)));
    }

    // A placeholder organisation is no employer: it never agrees (SAME_ORGANIZATION_*) with another placeholder.
    [Theory]
    [InlineData("-", "-", SubjectMissing)]
    [InlineData("N/A", "N/A", SubjectMissing)]
    [InlineData("N/A", "Sample Trading Co.", SubjectMissing)]
    [InlineData("Sample Trading Co.", "無", ProfileMissing)]
    [InlineData("Sample Trading Co.", "Sample Trading Co.", Exact)]
    public void A_placeholder_organisation_is_no_employer(string customer, string profile, ComparisonStatus status)
    {
        var period = new PartialDate(2010, 1, 1);
        var s = Subject("張文華") with { Employments = [new Employment(customer, "Director", period, period)] };
        var p = Profile("張文華") with { Roles = [new ProfileRole("Director", profile, period, period)] };

        Assert.Equal(status, EvidenceBuilder.EmploymentEvidence(s, p).Status);
    }
}
