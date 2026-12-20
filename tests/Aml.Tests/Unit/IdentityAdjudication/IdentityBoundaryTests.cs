using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>Boundaries, vocabularies and several-value inputs of the evidence rules, each pinned so a changed rule fails.</summary>
[Unit(typeof(EvidenceBuilder), typeof(RealDates), typeof(HardConflictGate))]
public class IdentityBoundaryTests
{
    private static ScreenedSubject Subject(PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob ?? new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

    private static SourceProfile Profile() =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    private static PartialDate D(int y, int? m = null, int? d = null) => new(y, m, d);

    [Theory]
    [InlineData(1989, null, null, 1990, null, null, true)]
    [InlineData(1991, null, null, 1990, null, null, false)]
    [InlineData(1990, 4, null, 1990, 5, null, true)]
    [InlineData(1990, 6, null, 1990, 5, null, false)]
    [InlineData(1990, null, null, 1990, 6, null, false)]  // the year alone cannot order dates in the same year
    [InlineData(1990, 5, 1, 1990, 5, 2, true)]
    [InlineData(1990, 5, 2, 1990, 5, 1, false)]
    [InlineData(1990, 5, 1, 1990, 5, 1, false)]
    [InlineData(1990, 5, null, 1990, 5, 3, false)]
    [InlineData(1990, 5, 1, 1990, 5, null, false)]
    public void Before_holds_only_when_every_date_a_can_be_precedes_every_date_b_can(int ay, int? am, int? ad, int by, int? bm, int? bd, bool before) =>
        Assert.Equal(before, RealDates.Before(D(ay, am, ad), D(by, bm, bd)));

    [Theory]
    [InlineData(19, true)]
    [InlineData(20, false)]  // exactly the minimum role age by the Profile's own DOB
    public void A_role_the_profiles_own_dob_makes_younger_than_14_is_a_source_quality_concern(int day, bool concern) =>
        Assert.Equal(concern, HardConflictGate.SourceQualityConcern(Profile() with
        {
            DatesOfBirth = [D(2000, 5, 20)],
            Roles = [new ProfileRole("經理", "宏遠投資股份有限公司", D(2014, 5, day))],
        }));

    [Theory]
    [InlineData("WIFE", "SPOUSE")]
    [InlineData("husband", "SPOUSE")]
    [InlineData("SPOUSE", "SPOUSE")]
    [InlineData("配偶", "SPOUSE")]
    [InlineData("妻", "SPOUSE")]
    [InlineData("夫", "SPOUSE")]
    [InlineData("FATHER", "PARENT")]
    [InlineData("MOTHER", "PARENT")]
    [InlineData("PARENT", "PARENT")]
    [InlineData("父", "PARENT")]
    [InlineData("母", "PARENT")]
    [InlineData("父親", "PARENT")]
    [InlineData("母親", "PARENT")]
    [InlineData("SON", "CHILD")]
    [InlineData("DAUGHTER", "CHILD")]
    [InlineData("CHILD", "CHILD")]
    [InlineData("子", "CHILD")]
    [InlineData("女", "CHILD")]
    [InlineData("兒子", "CHILD")]
    [InlineData("女兒", "CHILD")]
    [InlineData("BROTHER", "SIBLING")]
    [InlineData("SISTER", "SIBLING")]
    [InlineData("SIBLING", "SIBLING")]
    [InlineData("兄弟", "SIBLING")]
    [InlineData("姊妹", "SIBLING")]
    public void Every_relation_label_names_its_relation(string label, string relation) =>
        Assert.Equal($"SAME_NAMED_RELATIVE:{relation}", EvidenceBuilder.RelativeEvidence(EvidenceGroup.Relationship,
            [new Relative("許雅婷", label)], [new ProfileRelationship(new("2"), "許雅婷", relation)], Strength.Medium)?.Detail);

    // Born 1980-05-20: 19 on 1999-06-01, when adulthood was 20.
    [Theory]
    [InlineData("董事", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("董事長", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("副董事長", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("常務董事", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("獨立董事", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("監察人", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData(" director ", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("Supervisor", ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData("Director of Marketing", null)]  // the whole title must be listed
    [InlineData("經理", null)]
    public void Only_a_listed_adult_title_makes_a_minor_role_impossible(string title, string? code) =>
        Assert.Equal(code, HardConflictGate.Check(Subject(), Profile() with { Roles = [new ProfileRole(title, "宏遠投資股份有限公司", D(1999, 6, 1))] }));

    // The gate reads the one item it is given: an age 25 years from the customer's (45 on 2026-03-01) next to the name.
    [Fact]
    public void The_gate_reads_the_stated_age_of_the_item_it_is_given()
    {
        var item = new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "被告張文華（20歲）涉嫌詐欺。");
        Assert.Equal(ReasonCodes.StatedDobConflict, HardConflictGate.Check(Subject(), Profile(), EvidenceBuilder.Build(Subject(), Profile(), item), item));
    }

    [Fact]
    public void Documents_are_comparable_for_the_same_type_and_a_known_equal_country_and_imo_whatever_the_flag()
    {
        var passport = new Document("PASSPORT", "P00123456", "TW");
        Assert.True(EvidenceBuilder.AreComparable(passport, new(" passport ", "P00654321", " TW ")));
        Assert.False(EvidenceBuilder.AreComparable(passport, new("PASSPORT", "P00654321", "tw")));   // lower-case alpha-2 is no code
        Assert.False(EvidenceBuilder.AreComparable(passport, passport with { IssuingCountry = "JP" }));
        Assert.False(EvidenceBuilder.AreComparable(passport with { IssuingCountry = null }, passport with { IssuingCountry = null }));
        Assert.False(EvidenceBuilder.AreComparable(passport, passport with { IssuingCountry = null }));
        Assert.False(EvidenceBuilder.AreComparable(passport, new("TW_NATIONAL_ID", "A123456789", "TW")));
        Assert.True(EvidenceBuilder.AreComparable(new("IMO_NUMBER", "9123456", "PA"), new("IMO_NUMBER", "9123456")));
    }

    [Fact]
    public void A_subject_document_against_a_profile_without_documents_is_profile_missing_and_no_direct_identifier()
    {
        var r = IdentityDecisionPolicy.Decide(Subject() with { Document = new("TW_NATIONAL_ID", "A123456789") }, Profile());
        Assert.Equal(ProfileMissing, r.Evidence[EvidenceGroup.Document].Status);
        Assert.Contains(ReasonCodes.NoBilateralDirectIdentifier, r.ReasonCodes);

        // A comparable document on both sides is a direct identifier even when the real numbers differ.
        var conflict = IdentityDecisionPolicy.Decide(Subject() with { Document = new("PASSPORT", "P00123456", "TW") },
            Profile() with { Documents = [new("PASSPORT", "P00654321", "TW")] });
        Assert.Equal((1, ReasonCodes.DocumentIdentityConflict), (conflict.Stage3Row, conflict.ReasonCodes[0]));
        Assert.DoesNotContain(ReasonCodes.NoBilateralDirectIdentifier, conflict.ReasonCodes);
        var passport = IdentityDecisionPolicy.Decide(Subject() with { Document = new("TW_NATIONAL_ID", "A123456789") },
            Profile() with { Documents = [new("PASSPORT", "A123456789", "TW")] });
        Assert.Contains(ReasonCodes.NoBilateralDirectIdentifier, passport.ReasonCodes);
    }

    [Fact]
    public void Several_values_count_when_any_one_agrees()
    {
        var document = EvidenceBuilder.DocumentEvidence(new("PASSPORT", "P001", "TW"), [new("PASSPORT", "P009", "TW"), new("PASSPORT", "P001", "TW")]);
        Assert.Equal((Exact, Strength.Unique), (document.Status, document.Strength));

        var relative = EvidenceBuilder.RelativeEvidence(EvidenceGroup.Relationship, [new Relative("許雅婷", "妻")],
            [new ProfileRelationship(new("3"), "王大同", "Father"), new ProfileRelationship(new("2"), "許雅婷", "Wife")], Strength.Medium);
        Assert.Equal(Exact, relative?.Status);

        var other = EvidenceBuilder.OtherIdentifierEvidence("X123", [new OtherIdentifier("Ref", "Y999"), new OtherIdentifier("Ref", "X123")]);
        Assert.Equal(Exact, other?.Status);

        var employment = EvidenceBuilder.EmploymentEvidence(Subject() with
        {
            Employments = [new Employment("鍾記投資股份有限公司", null, D(2021), null), new Employment("鍾記投資股份有限公司", null, D(2016), null)],
        }, Profile() with { Roles = [new ProfileRole("總經理", "鐘記投資股份有限公司", D(2015), D(2020))] });
        Assert.Equal(EvidenceDetails.SameOrganizationPossiblePeriod, employment.Detail); // open end is possible, not certain
        var folded = EvidenceBuilder.EmploymentEvidence(Subject() with { Employments = [new Employment("鐘記投資股份有限公司", null, D(2016), null)] },
            Profile() with { Roles = [new ProfileRole("總經理", "鍾記投資股份有限公司", D(2015), D(2020))] });
        Assert.Equal(EvidenceDetails.SameOrganizationPossiblePeriod, folded.Detail);

        var subject = Subject() with
        {
            Addresses = [new Address("通訊地址", "東京都港区", null, "JP"), new Address("永久地址", "x", "新北市新莊區中華路35巷8號3樓", "TW")],
        };
        var same = EvidenceBuilder.AddressEvidence(subject, Profile() with
        { AddressCountries = ["TW"], AddressLines = ["臺北市大安區信義路四段1號", "台北縣新莊市中華路３５巷８號３樓"] });
        Assert.Equal("SAME_ADDRESS_NO_PERIOD", same.Detail); // the normalized text, not the raw one, is compared

        var nearest = EvidenceBuilder.AddressEvidence(subject with { Addresses = [subject.Addresses[1]] }, Profile() with
        { AddressCountries = ["TW"], AddressLines = ["臺北市大安區信義路四段1號", "新北市新莊區中華路35巷10號3樓"] });
        Assert.Equal("SOFT_DIFFERENCE（Jaccard 0.72，SIMILAR）", nearest.Detail); // the closest Profile line
        Assert.Equal("SOFT_DIFFERENCE", EvidenceBuilder.AddressEvidence(subject, Profile() with { AddressCountries = ["TW"] }).Detail);
        var atThreshold = EvidenceBuilder.AddressEvidence(Subject() with { Addresses = [new Address("通訊地址", "Alpha Beta", null, "US")] },
            Profile() with { AddressCountries = ["US"], AddressLines = ["Alpha"] });
        Assert.Equal("SOFT_DIFFERENCE（Jaccard 0.50，SIMILAR）", atThreshold.Detail); // the threshold itself is SIMILAR
    }

    [Fact]
    public void Missing_sides_and_kinds_are_kept_apart()
    {
        Assert.Equal(SubjectMissing, EvidenceBuilder.OtherIdentifierEvidence(null, [new OtherIdentifier("Ref", "X123")])?.Status);
        Assert.Null(EvidenceBuilder.RelativeEvidence(EvidenceGroup.Relationship, [], [], Strength.Medium));
        Assert.Null(EvidenceBuilder.Build(Subject(), Profile() with { Gender = Gender.Male })[EvidenceGroup.Gender].Detail);
        var fullDob = EvidenceBuilder.Build(Subject(), Profile() with { DatesOfBirth = [D(1980, 5, 20)] })[EvidenceGroup.DateOfBirth];
        Assert.Equal((Strength.High, (string?)null), (fullDob.Strength, fullDob.Detail));

        // A related person on the Profile is not a related company.
        var company = EvidenceBuilder.Build(Subject() with { Relatives = [new Relative("宏遠投資", "Shareholder", IsEntity: true)] },
            Profile() with { Relationships = [new ProfileRelationship(new("2"), "宏遠投資", "Shareholder")] });
        Assert.Equal(ProfileMissing, company[EvidenceGroup.CompanyAssociation].Status);
    }

    [Fact]
    public void An_event_before_the_minimum_role_age_is_uncertain_with_the_age()
    {
        var e = EvidenceBuilder.TemporalEvidence(Subject(D(2015, 1, 1)), Profile(), new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "x"));
        Assert.Equal((Uncertain, (string?)null, "最早事件時最多 11 歲"), (e?.Status, e?.Detail, e?.Note));
        var adult = EvidenceBuilder.TemporalEvidence(Subject(D(2000, 1, 1)), Profile(), new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "x"));
        Assert.Equal((Exact, ReasonCodes.TemporallyPlausible, "最早事件時最多 26 歲"), (adult?.Status, adult?.Detail, adult?.Note));
        // No item and no dated role: no event. The evidence of a pair with one item reads the item's date.
        Assert.Null(EvidenceBuilder.TemporalEvidence(Subject(D(2000, 1, 1)), Profile(), (NewsItem?)null));
        Assert.Equal(ReasonCodes.TemporallyPlausible,
            EvidenceBuilder.Build(Subject(D(2000, 1, 1)), Profile(), new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "x"))[EvidenceGroup.TemporalRole].Detail);
    }

    // An uncertain span (40多歲: 40–49 on 2026-03-01) allows every birth of its ages and two years either side, so births
    // from 1974-03-02 to 1988-03-01 (identity-rules.md#age-stated-in-a-source). Customer DOB → stated age detail.
    [Theory]
    [InlineData(1974, 1, 1, ReasonCodes.AgeDifferenceAtReport)]
    [InlineData(1974, 4, 1, ReasonCodes.AgeCompatibleAtReport)]
    [InlineData(1988, 1, 1, ReasonCodes.AgeCompatibleAtReport)]
    [InlineData(1988, 4, 1, ReasonCodes.AgeDifferenceAtReport)]
    public void An_uncertain_span_is_far_only_outside_its_births(int year, int month, int day, string detail)
    {
        var news = new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "張文華（40多歲）");
        var age = StatedAgeCheck.Check(Subject(D(year, month, day)), Profile(), news);
        Assert.Equal(detail, age?.Detail);
        Assert.StartsWith("報導年齡 40–49 歲；", age?.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void A_stated_age_is_noted_with_its_birth_arithmetic()
    {
        Assert.Null(StatedAges.FindStatedAge("某人45歲", ["", "張文華"])); // an empty name matches nothing

        var news = new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "張文華（45歲）");
        var age = StatedAgeCheck.Check(Subject(), Profile(), news);
        Assert.Equal((ReasonCodes.AgeCompatibleAtReport, "報導年齡 45 歲；依報導日期 2026-03-01 推算 45 歲"), (age?.Detail, age?.Note));

        var coarse = StatedAgeCheck.Check(Subject(D(1980)), Profile(), news);
        Assert.Equal((ReasonCodes.AgeNotComparable, "報導年齡 45 歲；缺少完整出生日期或報導日期，依報導日期 2026-03-01 可能為 45～46 歲，不比較"), (coarse?.Detail, coarse?.Note));
        Assert.Equal("報導年齡 45 歲；缺少完整出生日期或報導日期，無法換算",
            StatedAgeCheck.Check(Subject(D(1980)), Profile(), news with { PublishedOn = null })?.Note);
    }

    // A supplied reading's count of unreadable ages of zero or less gives no UNPARSEABLE:statedAge, never an exception: the
    // stated-age check gives no evidence (no age read) and Decide the REVIEW of a pair named alike with no birth date or document.
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public void A_count_of_unreadable_ages_of_zero_or_less_gives_no_finding(int invalidAges)
    {
        var stated = new NewsStated([], true, [], invalidAges, [], [], null);
        var news = new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "張文華涉嫌詐欺。");
        var findings = new List<string>();
        Assert.Null(StatedAgeCheck.Check(Subject(), [news], [stated], findings));
        Assert.Empty(findings);

        var r = IdentityDecisionPolicy.Decide(Subject() with { DateOfBirth = null }, Profile(), [news], [stated]);
        Assert.Equal(IdentityDecision.Review, r.Decision);
        Assert.DoesNotContain($"{Findings.Unparseable}:statedAge", r.Findings ?? []);
    }

    [Fact]
    public void A_stated_age_read_without_item_ids_names_no_sources()
    {
        var news = new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "張文華（45歲）涉嫌詐欺。");

        var age = StatedAgeCheck.Check(Subject(), [news], [NewsStated.Read(news.Text, ["張文華"])], findings: null);

        Assert.Equal((ReasonCodes.AgeCompatibleAtReport, (IReadOnlyList<string>?)null), (age?.Detail, age?.Sources));
    }

    // An age reaching before year 1 is a misreading, never a conflict (StatedAgeCheck): 44 at a report of the year 45 allows
    // a birth in the year 0, so it is compatible, however far the customer's DOB (the year 10).
    [Fact]
    public void An_age_reaching_before_year_1_is_never_a_conflict()
    {
        var news = new NewsItem(new("1"), "DOC1", "標題", "某報", D(45, 3, 1), "張文華（44歲）涉嫌詐欺。");
        var age = StatedAgeCheck.Check(Subject(D(10, 1, 1)), Profile(), news);
        Assert.Equal((ReasonCodes.AgeCompatibleAtReport, Direction.Neutral), (age?.Detail, age?.Direction));
    }

    // A customer born in the report's own year (2026, year only) is 0 at the report date: the note still gives that range
    // (identity-adjudication.md#age-stated-in-a-source). No item states no age.
    [Fact]
    public void A_partial_dob_in_the_report_year_gives_the_age_range_0_and_no_item_no_age()
    {
        var news = new NewsItem(new("1"), "DOC1", "標題", "某報", D(2026, 3, 1), "張文華（45歲）涉嫌詐欺。");

        var age = StatedAgeCheck.Check(Subject(D(2026)), Profile(), news);

        Assert.Equal((ReasonCodes.AgeNotComparable, "報導年齡 45 歲；缺少完整出生日期或報導日期，依報導日期 2026-03-01 可能為 0 歲，不比較"), (age?.Detail, age?.Note));
        Assert.Null(StatedAgeCheck.Check(Subject(), Profile(), (NewsItem?)null));
    }

    // Every age a partial DOB allows at a partial time point; the youngest is the oldest less one unless the birthday has surely come.
    [Theory]
    [InlineData(1980, null, null, 2026, 3, 1, "45～46 歲")]
    [InlineData(1980, 5, null, 2026, 3, 1, "45 歲")]   // March is before May: the birthday has not come
    [InlineData(1980, 2, null, 2026, 3, 1, "46 歲")]   // February: it has
    [InlineData(1980, 3, null, 2026, 3, 1, "45～46 歲")] // same month, day unknown
    [InlineData(1980, 3, 1, 2026, 3, 1, "46 歲")]     // the birthday itself
    [InlineData(1980, 5, 20, 2026, null, null, "45～46 歲")]
    [InlineData(2026, null, null, 2026, 3, 1, "0 歲")] // never below zero
    public void The_possible_age_range_covers_every_date_both_values_can_stand_for(int y, int? m, int? d, int ay, int? am, int? ad, string expected) =>
        Assert.Equal(expected, StatedAgeCheck.AgeRange(new PartialDate(y, m, d), new PartialDate(ay, am, ad)));

    private static PartialDate P(string value) => PartialDate.Parse(value)!.Value;

    [Theory]
    [InlineData("2015-03-01", "2019-06-30", "2016-01-01", "2018-12-31", null, null, EvidenceDetails.SameOrganizationSamePeriod, Direction.Support, Exact, Strength.Medium)]
    [InlineData("2015", "2019", "2017", "2021", null, null, EvidenceDetails.SameOrganizationSamePeriod, Direction.Support, Exact, Strength.Medium)]
    [InlineData("2015", "2018", "2018", "2021", null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2018-09", "2020-01", "2015", "2018", null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2018-09", "2020-01", "2015-01", "2018-03", null, null, EvidenceDetails.SameOrganizationNoCommonPeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2018-05-01", "2018-05-01", "2018-05-01", "2018-05-01", null, null, EvidenceDetails.SameOrganizationSamePeriod, Direction.Support, Exact, Strength.Medium)]
    [InlineData("2018", "2020", "2016", null, null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2021", null, "2016", "2019", null, null, EvidenceDetails.SameOrganizationNoCommonPeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2018", null, "2016", null, null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData(null, "2020", "2016", "2019", null, null, EvidenceDetails.SameOrganizationNoCommonPeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2020", "2018", "2016", "2021", null, null, EvidenceDetails.SameOrganizationNoCommonPeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2015", "2019", "2019", "2021", "2016", "2018", EvidenceDetails.SameOrganizationSamePeriod, Direction.Support, Exact, Strength.Medium)]
    // A period that starts in May of the year it ends in is a period (its end is the latest day of that year), inside a whole year.
    [InlineData("2018-05", "2018", "2018-01-01", "2018-12-31", null, null, EvidenceDetails.SameOrganizationSamePeriod, Direction.Support, Exact, Strength.Medium)]
    [InlineData("2018-01-01", "2018-12-31", "2018-05", "2018", null, null, EvidenceDetails.SameOrganizationSamePeriod, Direction.Support, Exact, Strength.Medium)]
    // A start year read as its last day ends after the other period: possible, not certain.
    [InlineData("2018", "2020", "2016", "2018-06-30", null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    // Periods that touch on one day, one end open: possible, at either end.
    [InlineData("2015-01-01", "2018-03-01", "2018-03-01", null, null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    [InlineData("2018-03-01", null, "2015-01-01", "2018-03-01", null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    // An end year read to its last day reaches a later start in that year.
    [InlineData("2015", "2018", "2018-06", null, null, null, EvidenceDetails.SameOrganizationPossiblePeriod, Direction.Neutral, Uncertain, Strength.None)]
    public void Employment_periods_support_only_when_every_date_reading_overlaps(
        string? subjectFrom, string? subjectTo, string? profileFrom, string? profileTo,
        string? secondProfileFrom, string? secondProfileTo, string detail,
        Direction direction, ComparisonStatus status, Strength strength)
    {
        var employment = new Employment("宏遠投資股份有限公司", null,
            subjectFrom is null ? null : P(subjectFrom), subjectTo is null ? null : P(subjectTo));
        var roles = new List<ProfileRole>();
        if (profileFrom is not null)
            roles.Add(new ProfileRole("經理", "宏遠投資股份有限公司", P(profileFrom), profileTo is null ? null : P(profileTo)));
        if (secondProfileFrom is not null)
            roles.Add(new ProfileRole("董事", "宏遠投資股份有限公司", P(secondProfileFrom), secondProfileTo is null ? null : P(secondProfileTo)));

        var evidence = EvidenceBuilder.EmploymentEvidence(Subject() with { Employments = [employment] },
            Profile() with { Roles = roles });

        Assert.Equal((direction, status, strength, detail), (evidence.Direction, evidence.Status, evidence.Strength, evidence.Detail));
    }

    [Fact]
    public void Possible_period_pair_wins_over_a_disjoint_pair()
    {
        var evidence = EvidenceBuilder.EmploymentEvidence(
            Subject() with
            {
                Employments =
                [
                    new Employment("宏遠投資股份有限公司", null, D(2015), D(2016)),
                    new Employment("宏遠投資股份有限公司", null, D(2020), D(2021)),
                ],
            },
            Profile() with { Roles = [new ProfileRole("經理", "宏遠投資股份有限公司", D(2016), D(2018))] });

        Assert.Equal((Direction.Neutral, Uncertain, Strength.None, EvidenceDetails.SameOrganizationPossiblePeriod),
            (evidence.Direction, evidence.Status, evidence.Strength, evidence.Detail));
    }

    [Theory]
    [InlineData("UNPARSEABLE:第 3 列", true)]
    [InlineData("AMBIGUOUS:Citizenship", false)]
    public void Only_an_unparseable_finding_is_a_source_quality_concern(string finding, bool concern) =>
        Assert.Equal(concern, HardConflictGate.SourceQualityConcern(Profile() with { Findings = [finding] }));
}
