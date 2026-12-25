using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(EvidenceBuilder))]
public class IdentityEvidenceTests
{
    private static ScreenedSubject Subject(PartialDate? dob = null, Gender gender = Gender.Male) =>
        new(SubjectRole.Customer, null, ["張文華"], gender, dob ?? new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

    private static SourceProfile Profile(params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    private static NewsItem News(string text) => new(new("1"), "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), text);

    private static readonly ProfileRole DirectorFrom2010 = new("董事", "宏遠投資股份有限公司", new PartialDate(2010, 1));

    [Fact]
    public void Role_impossible_for_the_profiles_own_dob_downgrades_to_review()
    {
        var born = new PartialDate(2000, 3, 1);
        var r = IdentityDecisionPolicy.Decide(Subject(born), Profile(born) with { Roles = [DirectorFrom2010] });
        Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.Review), (r.HardConflict, r.Decision));
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade], r.ReasonCodes);

        var year = IdentityDecisionPolicy.Decide(Subject(born), Profile(new PartialDate(2000)) with { Roles = [DirectorFrom2010] });
        Assert.Equal(IdentityDecision.Review, year.Decision);
        Assert.Contains(ReasonCodes.SourceQualityDowngrade, year.ReasonCodes);
    }

    [Fact]
    public void Unique_support_downgrades_a_validated_hard_conflict_to_review()
    {
        var id = new Document("TW_NATIONAL_ID", "A123456789", "TW");
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(2000, 3, 1)) with { Document = id },
            Profile() with { Roles = [DirectorFrom2010], Documents = [id] });
        Assert.Equal(IdentityDecision.Review, r.Decision);
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade], r.ReasonCodes);

        var plain = IdentityDecisionPolicy.Decide(Subject(new PartialDate(2000, 3, 1)), Profile() with { Roles = [DirectorFrom2010] });
        Assert.Equal(IdentityDecision.NoMatch, plain.Decision);
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent], plain.ReasonCodes);
    }

    [Theory]
    [InlineData("宏遠投資股份有限公司", 1, null, false)]
    [InlineData("", 1, null, true)]
    [InlineData("宏遠投資股份有限公司", null, null, true)]
    [InlineData("宏遠投資股份有限公司", 1, "UNPARSEABLE:職位", true)]
    public void Each_source_quality_concern_alone_downgrades_a_validated_hard_conflict(string organization, int? month, string? finding, bool downgraded)
    {
        var profile = Profile() with
        {
            Roles = [new ProfileRole("董事", organization, new PartialDate(2010, month))],
            Findings = finding is null ? [] : [finding],
        };
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(2000, 3, 1)), profile);
        Assert.Equal(ReasonCodes.ImpossibleAgeAtReportedEvent, r.HardConflict);
        Assert.Equal(downgraded ? IdentityDecision.Review : IdentityDecision.NoMatch, r.Decision);
        Assert.Equal(downgraded
            ? [ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade]
            : [ReasonCodes.ImpossibleAgeAtReportedEvent], r.ReasonCodes);
    }

    [Theory]
    [InlineData(Strength.Medium, false)]
    [InlineData(Strength.High, true)]
    public void High_or_unique_support_is_a_source_quality_concern(Strength strength, bool concern)
    {
        var evidence = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Support, Exact, strength),
        };
        Assert.Equal(concern, HardConflictGate.SourceQualityConcern(Profile(), evidence));
    }

    [Fact]
    public void Month_precision_subject_dob_never_fires_the_age_rule()
    {
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(2000, 3)), Profile() with { Roles = [DirectorFrom2010] });
        Assert.Null(r.HardConflict);
        Assert.Equal((6, IdentityDecision.Review), (r.Stage3Row, r.Decision));
    }

    [Theory]
    [InlineData(14, true)]
    [InlineData(15, false)]
    public void Role_starting_before_the_14th_birthday_is_an_impossible_age(int day, bool impossible)
    {
        var start = new PartialDate(2014, 3, day);
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(2000, 3, 15)),
            Profile() with { Roles = [new ProfileRole("總經理", "宏遠投資股份有限公司", start)] });
        Assert.Equal(impossible ? 13 : 14, new PartialDate(2000, 3, 15).MaxAgeAt(start));
        if (impossible)
        {
            Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.NoMatch), (r.HardConflict, r.Decision));
            Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent], r.ReasonCodes);
        }
        else
        {
            Assert.Null(r.HardConflict);
            Assert.Equal((6, IdentityDecision.Review), (r.Stage3Row, r.Decision));
            Assert.Equal(ReasonCodes.TemporallyPlausible, r.Evidence[EvidenceGroup.TemporalRole].Detail);
        }
    }

    [Fact]
    public void Coarser_profile_dob_covered_by_a_precise_one_cannot_mask_the_full_date_comparison()
    {
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1970, 6, 1)), Profile(new PartialDate(1970, 5, 1), new PartialDate(1970)));
        Assert.Equal(ReasonCodes.DobAgreesWithinTolerance, r.Evidence[EvidenceGroup.DateOfBirth].Detail);
        Assert.Equal((4, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));

        var far = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1973, 6, 1)), Profile(new PartialDate(1970, 5, 1), new PartialDate(1970)));
        Assert.Equal((ReasonCodes.FullDobConflict, IdentityDecision.NoMatch), (far.HardConflict, far.Decision));
    }

    [Theory]
    [InlineData("1980/5/20", "1980/5/20", Direction.Support, Exact, null, IdentityDecision.ProbableMatch)]
    [InlineData("1980/5/20", "1980/5/21", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1980/5/20", "1982/5/20", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1980/5/20", "1982/5/21", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1982/5/21", "1980/5/20", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1980", "1982", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1980", "1983", Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1980/5", "1980", Direction.Support, Partial, "BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE", IdentityDecision.ProbableMatch)]
    [InlineData("1980/5/20", "1982/5", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1980/5/20", "1982/6", Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1980/5/20", "1982", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("2000/2/29", "2002/2/28", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("2000/2/29", "2002/3/1", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1998/3/1", "2000/2/29", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1998/2/28", "2000/2/29", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData(null, "1950/1/1", Direction.Neutral, SubjectMissing, null, IdentityDecision.Review)]
    [InlineData("1980/5/20", null, Direction.Neutral, ProfileMissing, null, IdentityDecision.Review)]
    public void Birth_dates_more_than_two_years_apart_conflict_and_closer_ones_agree_within_tolerance(string? subject, string? profile,
        Direction direction, ComparisonStatus status, string? detail, IdentityDecision decision)
    {
        var s = Subject() with { DateOfBirth = PartialDate.Parse(subject) };
        var p = profile is null ? Profile() : Profile(PartialDate.Parse(profile)!.Value);
        var e = EvidenceBuilder.DateOfBirthEvidence(s, p);
        Assert.Equal((direction, status, detail), (e.Direction, e.Status, e.Detail));
        if (detail == ReasonCodes.DobAgreesWithinTolerance) Assert.Equal(Strength.Low, e.Strength);
        Assert.Equal(decision, IdentityDecisionPolicy.Decide(s, p).Decision);
    }

    [Fact]
    public void The_within_tolerance_note_says_how_far_apart_at_the_known_precision()
    {
        Assert.Equal("客戶 1980-05-20、名單 1982-05-20，相差 730 天，未逾 2 年，依出生日期容許規則視為相符",
            EvidenceBuilder.DateOfBirthEvidence(Subject(), Profile(new PartialDate(1982, 5, 20))).Note);
        Assert.Equal("客戶 1980-05-20、名單 1982，出生年相差 2 年，未逾 2 年，依出生日期容許規則視為相符",
            EvidenceBuilder.DateOfBirthEvidence(Subject(), Profile(new PartialDate(1982))).Note);
    }

    [Theory]
    [InlineData("1981/3/5", new[] { "1970/3/5" }, Direction.Neutral, Uncertain, "DOB_CALENDAR_YEAR_PATTERN", IdentityDecision.Review)]
    [InlineData("1970/3/5", new[] { "1981/3/5" }, Direction.Neutral, Uncertain, "DOB_CALENDAR_YEAR_PATTERN", IdentityDecision.Review)]
    [InlineData("1981/3/5", new[] { "1970/3/6" }, Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1981/3/5", new[] { "1971/3/5" }, Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1981/3/5", new[] { "1969/3/5" }, Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1981/3/5", new[] { "1970/3" }, Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1981/3/5", new[] { "1970" }, Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1981/3", new[] { "1970/3/5" }, Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1981/3/5", new[] { "1970/3/6", "1971" }, Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1981/3/5", new[] { "1950/1/1", "1970/3/5" }, Direction.Neutral, Uncertain, "DOB_CALENDAR_YEAR_PATTERN", IdentityDecision.Review)]
    public void Full_dates_exactly_eleven_years_apart_on_the_same_day_are_a_calendar_pattern_not_a_conflict(string subject, string[] profile,
        Direction direction, ComparisonStatus status, string detail, IdentityDecision decision)
    {
        var s = Subject() with { DateOfBirth = PartialDate.Parse(subject) };
        var p = Profile([.. profile.Select(d => PartialDate.Parse(d)!.Value)]);
        var e = EvidenceBuilder.DateOfBirthEvidence(s, p);
        Assert.Equal((direction, status, Strength.None, detail), (e.Direction, e.Status, e.Strength, e.Detail));
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal(decision, r.Decision);
        Assert.False(r.Evidence[EvidenceGroup.DateOfBirth].IsSupport);
        if (direction == Direction.Neutral)
        {
            Assert.Null(r.HardConflict);
            Assert.Equal(6, r.Stage3Row);
            Assert.DoesNotContain(r.MatchWeight!.Terms, t => t.Level.StartsWith("DATE_OF_BIRTH:", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("1970/3/5")]
    [InlineData("1992/3/5,1970/3/5")]
    public void The_calendar_pattern_note_names_both_dates_and_the_years_apart(string profile)
    {
        Assert.Equal("客戶 1981-03-05、名單 1970-03-05，出生年恰相差 11 年而月日相同，符合紀年換算錯誤（民國紀年誤植）的樣態；未自動判定，請覆核",
            EvidenceBuilder.DateOfBirthEvidence(Subject(new PartialDate(1981, 3, 5)), Profile([.. profile.Split(',').Select(d => PartialDate.Parse(d)!.Value)])).Note);
    }

    [Fact]
    public void A_far_birth_date_stated_in_news_beside_the_calendar_pattern_does_not_conclude()
    {
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1981, 3, 5)), Profile(new PartialDate(1970, 3, 5)), [News("張文華（1950年1月1日生）")]);
        Assert.Equal((IdentityDecision.Review, (int?)1, (string?)null), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Equal([ReasonCodes.NewsBirthDateDifference, ReasonCodes.DobCalendarYearPattern], r.ReasonCodes);
    }

    [Fact]
    public void Scattered_profile_dobs_with_one_fitting_the_calendar_pattern_give_no_contrast()
    {
        var s = Subject(new PartialDate(1981, 3, 5));
        var p = Profile(new PartialDate(1950, 1, 1), new PartialDate(1970, 3, 5));
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal(ReasonCodes.DobCalendarYearPattern, r.Evidence[EvidenceGroup.DateOfBirth].Detail);
        Assert.Empty(DecisionContrast.Of(r, s, p, []));
    }

    [Fact]
    public void The_calendar_pattern_leaves_a_gender_conflict_concluding()
    {
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1981, 3, 5), Gender.Female), Profile(new PartialDate(1970, 3, 5)));
        Assert.Equal((ReasonCodes.GenderConflict, IdentityDecision.NoMatch), (r.HardConflict, r.Decision));
    }

    [Theory]
    [InlineData(new[] { "1970/1/2", "1975/1/1" }, IdentityDecision.Review)]
    [InlineData(new[] { "1970/1/2" }, IdentityDecision.NoMatch)]
    public void A_dob_conflict_against_scattered_profile_dobs_is_downgraded_to_review(string[] dobs, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Subject(), Profile([.. dobs.Select(d => PartialDate.Parse(d)!.Value)]));
        Assert.Equal((ReasonCodes.FullDobConflict, decision), (r.HardConflict, r.Decision));
        Assert.Equal(decision == IdentityDecision.Review, r.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade));
    }

    [Theory]
    [InlineData(4, new[] { 1980, 1982 })]
    [InlineData(6, new[] { 1980, 1983 })]
    [InlineData(6, new[] { 1979, 1980, 1981 })]
    public void Profile_dobs_are_scattered_from_three_values_or_a_span_over_two_years(int row, int[] years)
    {
        var r = IdentityDecisionPolicy.Decide(Subject(), Profile(years.Select(y => new PartialDate(y)).ToArray()));
        var dob = r.Evidence[EvidenceGroup.DateOfBirth];
        Assert.Equal(row, r.Stage3Row);
        Assert.Equal(row == 4
            ? (Partial, Strength.Low, true, ReasonCodes.BirthYearMatchFullDateNotComparable)
            : (Partial, Strength.None, false, Findings.ProfileMultipleDob),
            (dob.Status, dob.Strength, dob.IsSupport, dob.Detail));
    }

    [Fact]
    public void Different_organization_stays_uncertain_and_blocks_row_4()
    {
        var profile = Profile(new PartialDate(1980)) with { Roles = [new ProfileRole("總經理", "宏遠投資股份有限公司", new PartialDate(2015))] };
        var r = IdentityDecisionPolicy.Decide(Subject() with { Employments = [new Employment("和平商業銀行", null, null, null)] }, profile);
        Assert.Equal((Uncertain, "DIFFERENT_ORGANIZATION"), (r.Evidence[EvidenceGroup.Employment].Status, r.Evidence[EvidenceGroup.Employment].Detail));
        Assert.Equal((5, IdentityDecision.Review), (r.Stage3Row, r.Decision));
    }

    [Fact]
    public void Document_of_another_type_does_not_block_row_4()
    {
        var r = IdentityDecisionPolicy.Decide(Subject() with { Document = new Document("TW_NATIONAL_ID", "A123456789", "TW") },
            Profile(new PartialDate(1980)) with { Documents = [new Document("PASSPORT", "300000001", "TW")] });
        Assert.Equal((Uncertain, EvidenceBuilder.NotComparable), (r.Evidence[EvidenceGroup.Document].Status, r.Evidence[EvidenceGroup.Document].Detail));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));
    }

    private static readonly Document NationalId = new("TW_NATIONAL_ID", "A123456789", "TW");

    public static TheoryData<string, ScreenedSubject, SourceProfile, string?, IdentityDecision, string?, int?, string[]> GenderCells() => new()
    {
        { "opposite, nothing else", Subject(), Profile() with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, birth year agrees (LOW)", Subject(), Profile(new PartialDate(1980)) with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, customer without DOB", Subject() with { DateOfBirth = null }, Profile(new PartialDate(1980)) with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, suspect role date (no organization)", Subject(), Profile() with { Gender = Gender.Female, Roles = [new ProfileRole("董事", "", new PartialDate(2010, 1))] }, null,
            IdentityDecision.NoMatch, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict] },
        { "opposite, agreeing document (UNIQUE)", Subject() with { Document = NationalId }, Profile() with { Gender = Gender.Female, Documents = [NationalId] }, null,
            IdentityDecision.Review, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade] },
        { "opposite, full DOB agrees (HIGH)", Subject(), Profile(new PartialDate(1980, 5, 20)) with { Gender = Gender.Female }, null,
            IdentityDecision.Review, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade] },
        { "opposite, unparseable Profile value", Subject(), Profile() with { Gender = Gender.Female, Findings = ["UNPARSEABLE:出生日期"] }, null,
            IdentityDecision.Review, ReasonCodes.GenderConflict, null, [ReasonCodes.GenderConflict, ReasonCodes.SourceQualityDowngrade] },
        { "opposite, a birth-date rule fires first", Subject(), Profile(new PartialDate(1970, 1, 2)) with { Gender = Gender.Female }, null,
            IdentityDecision.NoMatch, ReasonCodes.FullDobConflict, null, [ReasonCodes.FullDobConflict] },
        { "customer gender missing", Subject() with { Gender = null }, Profile(new PartialDate(1980)) with { Gender = Gender.Female }, null,
            IdentityDecision.Review, null, 5, [ReasonCodes.PartialSupportOnly, ReasonCodes.NoBilateralDirectIdentifier] },
        { "Profile gender missing", Subject(), Profile(new PartialDate(1980)) with { Gender = null }, null,
            IdentityDecision.Review, null, 5, [ReasonCodes.PartialSupportOnly, ReasonCodes.NoBilateralDirectIdentifier] },
        { "news states the opposite, Profile gender missing", Subject(), Profile(new PartialDate(1980)) with { Gender = null }, "張文華（女）涉嫌詐欺。",
            IdentityDecision.Review, null, 5, [ReasonCodes.PartialSupportOnly, ReasonCodes.NewsGenderDifference, ReasonCodes.NoBilateralDirectIdentifier] },
        { "entity record", Subject(), Profile() with { Gender = Gender.Female, RecordType = "Entity" }, null,
            IdentityDecision.Review, null, null, [ReasonCodes.NonPersonSubjectReview] },
    };

    [Theory]
    [MemberData(nameof(GenderCells))]
    public void A_profile_gender_opposite_to_the_customers_concludes_no_match(string cell, ScreenedSubject s, SourceProfile p, string? news,
        IdentityDecision decision, string? hard, int? row, string[] reasons)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, news is null ? null : News(news));
        Assert.Equal((cell, decision, hard, row), (cell, r.Decision, r.HardConflict, r.Stage3Row));
        Assert.Equal(reasons, r.ReasonCodes);
    }

    [Fact]
    public void Age_at_the_event_is_not_compared_with_the_report_date()
    {
        var r = IdentityDecisionPolicy.Decide(Subject(), Profile(), News("張文華時年30歲時涉嫌詐欺。"));
        Assert.Equal((Uncertain, ReasonCodes.AgeNotComparable, "報導年齡 30 歲（事件當時）；事件日期未知，不與報導日期比較"),
            (r.Evidence[EvidenceGroup.StatedAge].Status, r.Evidence[EvidenceGroup.StatedAge].Detail, r.Evidence[EvidenceGroup.StatedAge].Note));
        Assert.DoesNotContain(ReasonCodes.AgeDifferenceAtReport, r.ReasonCodes);
        Assert.Equal(30, StatedAges.FindStatedAge("張文華時年30歲時涉嫌詐欺。", ["張文華"]));
    }

    [Theory]
    [InlineData(2003, 2022, 12, 31, ReasonCodes.ImpossibleRoleAtReportedEvent)]
    [InlineData(2004, 2023, 1, 1, null)]
    [InlineData(2002, 2022, 12, 31, null)]
    [InlineData(2005, 2023, 1, 1, ReasonCodes.ImpossibleRoleAtReportedEvent)]
    public void Adult_only_titles_follow_the_adulthood_age_in_force_at_the_role_start(int born, int year, int month, int day, string? expected)
    {
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(born, 6, 1)), Profile() with
        { Roles = [new ProfileRole("董事", "宏遠投資股份有限公司", new PartialDate(year, month, day))] });
        Assert.Equal(expected, r.HardConflict);
    }
}
