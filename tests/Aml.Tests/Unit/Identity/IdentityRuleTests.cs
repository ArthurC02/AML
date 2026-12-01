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
    [InlineData("pending hard conflict", IdentityDecision.Review, null, ReasonCodes.DeathBeforeCustomerBirth)]
    [InlineData("downgraded hard conflict", IdentityDecision.Review, null, ReasonCodes.FullDobConflict, ReasonCodes.SourceQualityDowngrade)]
    [InlineData("not a Person record", IdentityDecision.Review, null)]
    [InlineData("model-read person", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("entity subject", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("number masked on one side", IdentityDecision.Review, Stage3Rows.Conflict)]
    [InlineData("number masked on both sides", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("number masked with another mark on both sides", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("number masked with another mark beside the shorter number", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("number one repeated character", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("number shorter than four", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("type null on both sides", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("type blank on both sides", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("issuing country blank on both sides", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier)]
    [InlineData("death before account opening", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.DeathBeforeAccountOpening)]
    [InlineData("notes state a far birth date", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NotesBirthDateConflict)]
    [InlineData("news birth date differs from an agreeing Profile DOB", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NewsBirthDateDifference)]
    [InlineData("news gender differs from an agreeing Profile gender", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NewsGenderDifference)]
    [InlineData("stated age differs", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData("a Direction.Conflict group: news gender without a Profile gender", IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier, null, ReasonCodes.NewsGenderDifference)]
    public void A_blocked_direct_match_keeps_the_old_identity_decision(string blocker, IdentityDecision decision, int? row,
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
            "stated age differs" => (s, withDob),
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
            "pending hard conflict" => (s, p with { DateOfDeath = new PartialDate(1970) }),
            "downgraded hard conflict" => (s, p with { DatesOfBirth = [new PartialDate(1975, 5, 20)] }),
            "not a Person record" => (s, p with { RecordType = "Company" }),
            "model-read person" => (s, p with { Findings = [PageCandidates.ModelRead] }),
            "entity subject" => (s with { PartyType = "法人" }, p),
            _ => throw new ArgumentOutOfRangeException(nameof(blocker), blocker, null),
        };
        IReadOnlyList<NewsItem> news = blocker switch
        {
            "news birth date differs from an agreeing Profile DOB" => [News("張文華（1950年3月12日生）")],
            "news gender differs from an agreeing Profile gender" or "a Direction.Conflict group: news gender without a Profile gender" => [News("張文華（女）")],
            "stated age differs" => [News("張文華（70歲）")],
            _ => [],
        };
        var identity = IdentityDecisionPolicy.Decide(s, p, news);
        Assert.Equal((decision, row, hardConflict), (identity.Decision, identity.Stage3Row, identity.HardConflict));
        if (additionalReason is not null) Assert.Contains(additionalReason, identity.ReasonCodes);
        if (blocker.StartsWith("a Direction.Conflict group", StringComparison.Ordinal))
            Assert.Contains(identity.Evidence.Values, v => v.Direction == Direction.Conflict);
        Assert.DoesNotContain("DIRECT_DOCUMENT_MATCH", identity.ReasonCodes);
    }

    // The requester's reading (handoff 060, returned rule 3): none of these is strong evidence against the pair.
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
        Assert.True(DirectDocumentMatch.Matches(s, p, evidence, hardConflict: null, reasonCodes: []));
        Assert.False(DirectDocumentMatch.Matches(s, p, evidence, hardConflict: null, reasonCodes: [ReasonCodes.SourceQualityDowngrade]));
    }

    [Fact]
    public void Different_number_for_the_same_key_is_a_conflict_and_other_documents_are_not_comparable()
    {
        var conflict = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId },
            Profile("張文華") with { Documents = [new("TW_NATIONAL_ID", "A223456788", "TW")] });
        Assert.Equal((1, IdentityDecision.Review), (conflict.Stage3Row, conflict.Decision));
        Assert.Equal(ReasonCodes.DocumentIdentityConflict, conflict.ReasonCodes[0]);

        var passport = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId },
            Profile("張文華") with { Documents = [new("PASSPORT", "A123456789", "TW")] });
        Assert.Equal((Uncertain, "NOT_COMPARABLE"), (passport.Evidence[EvidenceGroup.Document].Status, passport.Evidence[EvidenceGroup.Document].Detail));
    }

    [Fact]
    public void A_dob_conflict_closes_the_pair_in_stage_1_before_a_document_conflict_reaches_row_1()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華") with { Document = NationalId }, Profile("張文華") with
        { DatesOfBirth = [new PartialDate(1982, 5, 21)], Documents = [new("TW_NATIONAL_ID", "A223456788", "TW")] });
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
    [InlineData("法人", true)]
    [InlineData("Company", true)]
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

        var death = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華") with { DateOfDeath = new PartialDate(1979) });
        Assert.Equal((ReasonCodes.DeathBeforeCustomerBirth, IdentityDecision.Review), (death.HardConflict, death.Decision));

        var sameYear = IdentityDecisionPolicy.Decide(Subject("張文華"), Profile("張文華") with { DateOfDeath = new PartialDate(1980) });
        Assert.Null(sameYear.HardConflict); // precision too coarse to say death came first
        Assert.True(HardConflictGate.Before(new PartialDate(1980, 4), new PartialDate(1980, 5, 20)));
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

    [Fact]
    public void Stated_age_without_full_dob_is_not_comparable()
    {
        var r = IdentityDecisionPolicy.Decide(Subject("張文華", new PartialDate(1980)), Profile("張文華"), News("張文華（60歲）涉嫌詐欺。"));
        Assert.Equal(Uncertain, r.Evidence[EvidenceGroup.StatedAge].Status);
        Assert.Equal(6, r.Stage3Row);
    }
}
