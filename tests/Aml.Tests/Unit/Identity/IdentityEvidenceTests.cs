using Aml.Core.Cases;
using Aml.Core.Identity;
using Aml.Core.PublicText;
using Aml.Core.Scoring;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using Aml.Infra.Txt;
using static Aml.Core.Shared.ComparisonStatus;

namespace Aml.Tests.Unit.Identity;

/// <summary>Date parsing, the source-quality downgrade, Profile DOB handling, employment and document comparability, gender conflict and stated ages.</summary>
public class IdentityEvidenceTests
{
    private static ScreenedSubject Subject(PartialDate? dob = null, Gender gender = Gender.Male) =>
        new(SubjectRole.Customer, null, ["張文華"], gender, dob ?? new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

    private static SourceProfile Profile(params PartialDate[] dobs) =>
        new("DJ:1", Gender.Male, ["張文華"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    private static NewsItem News(string text) => new("1", "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), text);

    // Date parsing.

    [Theory]
    [InlineData("1990/13/45")]
    [InlineData("2023/2/29")]
    [InlineData("62/6/12")]       // a ROC year without 民國 is never guessed
    [InlineData("1799")]
    [InlineData("9999/1/1")]      // a placeholder year
    [InlineData("1970/00/15")]
    [InlineData("1970/4/31")]
    [InlineData("abc")]
    // Not a date (ruling 2): placeholders, a year of 0 or 9999, a day that does not exist.
    [InlineData("1900-01-01")]
    [InlineData("1900-00-00")]
    [InlineData("1899-12-30")]
    [InlineData("1899-12-31")]
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    [InlineData("1980-02-30")]
    // ROC year 0 (ruling 3).
    [InlineData("民國0年1月1日")]
    [InlineData("民國00年00月00日")]
    // A cell holding more than one date (ruling 5): a time may follow, nothing else; two dates are not one.
    [InlineData("1950-01-01 1980-05-20")]
    [InlineData("1950-01-01 (est.)")]
    [InlineData("1950-01-01 ?")]
    [InlineData("1985/01/01 2010/01/01")]
    // Forms not read (ruling 14).
    [InlineData("69/05/20")]
    [InlineData("DOB: 1980-05-20")]
    [InlineData("Mar 12, 1950")]
    // A leading-zero ROC year is three parts with / only; a ROC year of 100 or more needs 民國 (h068, review 067 problem 1).
    [InlineData("010.05")]
    [InlineData("069-05")]
    [InlineData("069/05")]
    [InlineData("069-05-20")]
    [InlineData("069.05.20")]
    [InlineData("105/05/20")]
    // A 0 month or day outside the zero-padded numeric form with - or /.
    [InlineData("0 March 1950")]
    [InlineData("March 0, 1950")]
    [InlineData("1980年5月0日")]
    [InlineData("1980年0月0日")]
    [InlineData("民國69年0月0日")]
    [InlineData("1980.05.00")]
    [InlineData("19800500")]
    [InlineData("1980-5-0")]
    [InlineData("1980-00")]
    // 民國 needs 年, a month 月 and a day 日; nothing is read from a loose number after it.
    [InlineData("民國69")]
    [InlineData("民國69年5")]
    [InlineData("民國69年5月20")]
    [InlineData("1980年5月20")]
    [InlineData("民國69年 10, 1985")]
    // Placeholders written coarser or with zeros.
    [InlineData("1900")]
    [InlineData("1900-01")]
    [InlineData("1900-01-00")]
    [InlineData("1899-12")]
    [InlineData("1899-12-00")]
    [InlineData("1899")]
    [InlineData("1899-00-00")]
    public void Invalid_dates_are_null(string raw) => Assert.Null(PartialDate.Parse(raw));

    [Theory]
    [InlineData("1970/00/00", "1970", DatePrecision.Year)]
    [InlineData("1970/5/00", "1970-05", DatePrecision.Month)]
    [InlineData("1973/6/12 00:00:00", "1973-06-12", DatePrecision.Day)]
    [InlineData("民國62年6月12日", "1973-06-12", DatePrecision.Day)]
    [InlineData("民國62年6月", "1973-06", DatePrecision.Month)]
    [InlineData("2024/2/29", "2024-02-29", DatePrecision.Day)]
    [InlineData("1800", "1800", DatePrecision.Year)]
    [InlineData("１９７３／６／１２", "1973-06-12", DatePrecision.Day)]
    [InlineData("１９７０－０５", "1970-05", DatePrecision.Month)]
    // Forms read (ruling 14).
    [InlineData("1980年5月20日", "1980-05-20", DatePrecision.Day)]
    [InlineData("1980.05.20", "1980-05-20", DatePrecision.Day)]
    [InlineData("19800520", "1980-05-20", DatePrecision.Day)]
    [InlineData("民國 69 年 5 月 20 日", "1980-05-20", DatePrecision.Day)]
    [InlineData("069/05/20", "1980-05-20", DatePrecision.Day)]   // a leading zero makes a three-digit ROC year
    [InlineData("12 March 1950", "1950-03-12", DatePrecision.Day)]
    [InlineData("March 12, 1950", "1950-03-12", DatePrecision.Day)]
    // A time after the date (ruling 5); a date after today is still a date here, the analysis date bounds it (IsRealDate).
    [InlineData("1980-05-20T10:00:00+08:00", "1980-05-20", DatePrecision.Day)]
    [InlineData("2026/9/10 下午 01:00:15", "2026-09-10", DatePrecision.Day)]
    [InlineData("2026-12-31", "2026-12-31", DatePrecision.Day)]
    // 1970-01-01 and every 1970 date are real (h064 ruling 2); a zero-padded 00 with - or / lowers the precision.
    [InlineData("1970-01-01", "1970-01-01", DatePrecision.Day)]
    [InlineData("1970-00-00", "1970", DatePrecision.Year)]
    [InlineData("1980-05-00", "1980-05", DatePrecision.Month)]
    [InlineData("1980/00/00", "1980", DatePrecision.Year)]
    [InlineData("012/05/20", "1923-05-20", DatePrecision.Day)]
    [InlineData("民國69年", "1980", DatePrecision.Year)]
    // The same date written twice in one cell is one date.
    [InlineData("1980-05-20 1980-05-20", "1980-05-20", DatePrecision.Day)]
    public void Valid_dates_keep_their_precision(string raw, string expected, DatePrecision precision)
    {
        var d = PartialDate.Parse(raw)!.Value;
        Assert.Equal((expected, precision), (d.ToString(), d.Precision));
    }

    [Theory]
    [InlineData("1980/05/20 / 1950/01/01", "1980-05-20,1950-01-01")]
    [InlineData("1950-01-01 1980-05-20", "1950-01-01,1980-05-20")]
    [InlineData("1980-05-20", "1980-05-20")]
    [InlineData("1950-01-01 (est.)", null)]
    [InlineData("1950-01-01 99:99", null)]
    [InlineData("1950-01-01 23:45 PM", null)]
    [InlineData("1980-05-20 1900-01-01", null)]   // a placeholder in the cell leaves the cell unparseable
    [InlineData("1980-05-20 1980-05-20", "1980-05-20")]
    [InlineData("1980-05-20 1980/05/20 1950-01-01", "1980-05-20,1950-01-01")]
    [InlineData("民國69年 12 1980", null)]
    [InlineData("", null)]
    public void A_cell_reads_as_every_date_it_holds(string raw, string? expected) =>
        Assert.Equal(expected, PartialDate.ParseAll(raw) is { } dates ? string.Join(",", dates) : null);

    [Theory]
    [InlineData(1980, 2, 30)]
    [InlineData(1980, 13, null)]
    [InlineData(1980, null, 5)]
    [InlineData(0, null, null)]
    [InlineData(10000, null, null)]
    public void A_date_with_a_month_or_day_that_does_not_exist_cannot_be_built(int year, int? month, int? day) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartialDate(year, month, day));

    [Fact]
    public void Copying_a_leap_day_cannot_set_a_non_leap_year()
    {
        var date = new PartialDate(1980, 2, 29);
        Assert.Throws<ArgumentOutOfRangeException>(() => date with { Year = 1981 });
        Assert.Equal(new DateOnly(1984, 2, 29), (date with { Year = 1984 }).LatestDay);
    }

    // The analysis date bounds a date to the day; without it only the placeholder and calendar checks apply.
    [Theory]
    [InlineData(2026, 12, 1, true, true)]
    [InlineData(2026, 12, 2, true, false)]
    [InlineData(2026, 12, null, true, true)]
    [InlineData(2027, null, null, true, false)]
    [InlineData(2099, 1, 1, true, false)]
    [InlineData(9999, 12, 31, false, false)]
    [InlineData(1, 1, 1, false, false)]
    [InlineData(1970, 1, 1, true, true)]
    [InlineData(1900, null, null, false, false)]
    [InlineData(1900, 1, null, false, false)]
    [InlineData(1899, 12, null, false, false)]
    [InlineData(1899, null, null, false, false)]
    [InlineData(1898, null, null, true, true)]
    [InlineData(1900, 1, 1, false, false)]
    [InlineData(1980, 5, 20, true, true)]
    public void A_real_date_is_no_placeholder_and_not_after_the_analysis_date(int year, int? month, int? day, bool withoutAsOf, bool withAsOf)
    {
        var d = new PartialDate(year, month, day);
        Assert.Equal((withoutAsOf, withAsOf), (d.IsRealDate(), d.IsRealDate(new DateOnly(2026, 12, 1))));
    }

    // Source-quality downgrade.

    private static readonly ProfileRole DirectorFrom2010 = new("董事", "宏遠投資股份有限公司", new PartialDate(2010, 1));

    [Fact]
    public void Role_impossible_for_the_profiles_own_dob_downgrades_to_review()
    {
        var born = new PartialDate(2000, 3, 1);
        var r = IdentityDecisionPolicy.Decide(Subject(born), Profile(born) with { Roles = [DirectorFrom2010] });
        Assert.Equal((ReasonCodes.ImpossibleAgeAtReportedEvent, IdentityDecision.Review), (r.HardConflict, r.Decision));
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.SourceQualityDowngrade], r.ReasonCodes);

        // Year-only Profile DOB: only LOW support, but the role is still impossible for the Profile itself.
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

        // Without the document and the Profile DOB, nothing questions the source: the validated rule still closes the pair.
        var plain = IdentityDecisionPolicy.Decide(Subject(new PartialDate(2000, 3, 1)), Profile() with { Roles = [DirectorFrom2010] });
        Assert.Equal(IdentityDecision.NoMatch, plain.Decision);
        Assert.Equal([ReasonCodes.ImpossibleAgeAtReportedEvent], plain.ReasonCodes);
    }

    // Born 2000-03-01, director from 2010: the age rule fires. Each row adds exactly one concern to a Profile without a DOB.
    [Theory]
    [InlineData("宏遠投資股份有限公司", 1, null, false)]
    [InlineData("", 1, null, true)]                                  // dated role without its organization
    [InlineData(" ", 1, null, true)]
    [InlineData("宏遠投資股份有限公司", null, null, true)]             // role dated to the year only
    [InlineData("宏遠投資股份有限公司", 1, "UNPARSEABLE:職位", true)]  // a Profile value the reader could not parse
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

    // In a full decision HIGH support only comes from a full DOB, and that Profile DOB already makes the role impossible
    // for the Profile itself, so the support condition is checked on its own.
    [Theory]
    [InlineData(Strength.Low, false)]
    [InlineData(Strength.Medium, false)]
    [InlineData(Strength.High, true)]
    [InlineData(Strength.Unique, true)]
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

    // Born 2000-03-15: 13 the day before the 14th birthday, 14 on it.
    [Theory]
    [InlineData(14, true)]
    [InlineData(15, false)]
    [InlineData(16, false)]
    public void Role_starting_before_the_14th_birthday_is_an_impossible_age(int day, bool impossible)
    {
        var start = new PartialDate(2014, 3, day);
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(2000, 3, 15)),
            Profile() with { Roles = [new ProfileRole("總經理", "宏遠投資股份有限公司", start)] });
        Assert.Equal(impossible ? 13 : 14, HardConflictGate.MaxAgeAt(new PartialDate(2000, 3, 15), start));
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
    public void GC_01_stays_no_match()
    {
        var a = CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCases.GoldenCaseTests.Folder("GC-01")));
        Assert.All(a.Hits, h => Assert.Equal(IdentityDecision.NoMatch, h.Identity.Decision));
        Assert.All(a.Hits, h => Assert.DoesNotContain(ReasonCodes.SourceQualityDowngrade, h.Identity.ReasonCodes));
    }

    // Coarser Profile DOBs.

    [Fact]
    public void Coarser_profile_dob_covered_by_a_precise_one_cannot_mask_the_full_date_comparison()
    {
        // 1970 alone would agree on the year; the full 1970-05-01 decides: a month apart, agreement within tolerance.
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1970, 6, 1)), Profile(new PartialDate(1970, 5, 1), new PartialDate(1970)));
        Assert.Equal(ReasonCodes.DobAgreesWithinTolerance, r.Evidence[EvidenceGroup.DateOfBirth].Detail);
        Assert.Equal((4, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));

        var far = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1973, 6, 1)), Profile(new PartialDate(1970, 5, 1), new PartialDate(1970)));
        Assert.Equal((ReasonCodes.FullDobConflict, IdentityDecision.NoMatch), (far.HardConflict, far.Decision));
    }

    // Birth-date tolerance (identity-adjudication.md#birth-date-tolerance): customer DOB, Profile DOB (null = missing) →
    // DATE_OF_BIRTH evidence and the identity decision. Name, gender and nationality agree, nothing else is compared.
    [Theory]
    [InlineData("1980/5/20", "1980/5/20", Direction.Support, Exact, null, IdentityDecision.ProbableMatch)]                         // 0 days
    [InlineData("1980/5/20", "1980/5/21", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)] // 1 day
    [InlineData("1980/5/20", "1982/5/20", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)] // exactly 2 years
    [InlineData("1980/5/20", "1982/5/21", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]            // 2 years + 1 day
    [InlineData("1982/5/21", "1980/5/20", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]            // either order
    [InlineData("1980", "1982", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]          // years differ by 2
    [InlineData("1980", "1983", Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]                          // years differ by 3
    [InlineData("1980/5", "1980", Direction.Support, Partial, "BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE", IdentityDecision.ProbableMatch)]
    [InlineData("1980/5", "1982/5", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1980/5", "1982/6", Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]                      // 1980-05-31 to 1982-06-01
    [InlineData("1980/5/20", "1982/5", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]  // 1982-05-01 may be within
    [InlineData("1980/5/20", "1982/6", Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1980/5/20", "1982", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1980/12", "1983", Direction.Conflict, Conflict, "DOB_CONFLICT", IdentityDecision.NoMatch)]                       // 1980-12-31 to 1983-01-01
    [InlineData("2000/2/29", "2002/2/28", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)] // 29 Feb + 2 years = 28 Feb
    [InlineData("2000/2/29", "2002/3/1", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("1998/3/1", "2000/2/29", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)]
    [InlineData("1998/2/28", "2000/2/29", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData("民國69年5月20日", "1982/5/20", Direction.Support, Partial, "DOB_AGREES_WITHIN_TOLERANCE", IdentityDecision.ProbableMatch)] // ROC 69 = 1980
    [InlineData("民國69年5月20日", "民國71年5月21日", Direction.Conflict, Conflict, "FULL_DOB_CONFLICT", IdentityDecision.NoMatch)]
    [InlineData(null, "1950/1/1", Direction.Neutral, SubjectMissing, null, IdentityDecision.Review)]                              // missing is no conflict
    [InlineData("1980/5/20", null, Direction.Neutral, ProfileMissing, null, IdentityDecision.Review)]
    public void Birth_dates_more_than_two_years_apart_conflict_and_closer_ones_agree_within_tolerance(string? subject, string? profile,
        Direction direction, ComparisonStatus status, string? detail, IdentityDecision decision)
    {
        var s = Subject() with { DateOfBirth = PartialDate.Parse(subject) };
        var p = profile is null ? Profile() : Profile(PartialDate.Parse(profile)!.Value);
        var e = EvidenceBuilder.DateOfBirthEvidence(s, p);
        Assert.Equal((direction, status, detail), (e.Direction, e.Status, e.Detail));
        if (detail == ReasonCodes.DobAgreesWithinTolerance) Assert.Equal(Strength.Low, e.Strength); // the weakest DOB support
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
    [InlineData(new[] { "1970/1/2", "1975/1/1" }, IdentityDecision.Review)]     // scattered Profile DOBs (over 2 years apart): downgraded
    [InlineData(new[] { "1970/1/2" }, IdentityDecision.NoMatch)]
    public void A_dob_conflict_against_scattered_profile_dobs_is_downgraded_to_review(string[] dobs, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Subject(), Profile([.. dobs.Select(d => PartialDate.Parse(d)!.Value)]));
        Assert.Equal((ReasonCodes.FullDobConflict, decision), (r.HardConflict, r.Decision));
        Assert.Equal(decision == IdentityDecision.Review, r.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade));
    }

    // Many or scattered Profile DOBs.

    [Fact]
    public void Agreeing_with_one_of_many_scattered_dobs_is_not_support()
    {
        var decade = Enumerable.Range(1960, 10).Select(y => new PartialDate(y)).ToArray();
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1965, 4, 1)), Profile(decade));
        var dob = r.Evidence[EvidenceGroup.DateOfBirth];
        Assert.Equal((Partial, Strength.None, false), (dob.Status, dob.Strength, dob.IsSupport));
        Assert.NotEqual(IdentityDecision.ProbableMatch, r.Decision);
        Assert.Equal(6, r.Stage3Row);

        var span = IdentityDecisionPolicy.Decide(Subject(new PartialDate(1965, 4, 1)), Profile(new PartialDate(1960), new PartialDate(1965)));
        Assert.Equal((6, IdentityDecision.Review), (span.Stage3Row, span.Decision)); // two values, but over two years apart
        Assert.DoesNotContain(FellegiSunter.Score(span.Evidence).Groups, g => g.Group == EvidenceGroup.DateOfBirth);
    }

    // Subject born 1980-05-20; name, gender and nationality agree, so a supporting birth year reaches row 4.
    [Theory]
    [InlineData(4, new[] { 1980, 1982 })]         // a span of exactly two years is not scattered
    [InlineData(6, new[] { 1980, 1983 })]
    [InlineData(6, new[] { 1979, 1980, 1981 })]   // three values are many even within two years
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
    public void Fellegi_sunter_full_dob_agreement_weighs_m_over_one_in_13700()
    {
        var evidence = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Support, Exact, Strength.High),
        };
        Assert.Equal(Math.Log2(0.91 * 13_700), Assert.Single(FellegiSunter.Score(evidence).Groups).Weight, 6); // DOB m 0.91, HIGH u 1/13,700
    }

    [Fact]
    public void Fellegi_sunter_dob_conflict_weighs_one_minus_m_over_one_minus_the_high_u()
    {
        var evidence = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.High),
        };
        Assert.Equal(Math.Log2((1 - 0.91) / (1 - 1.0 / 13_700)), Assert.Single(FellegiSunter.Score(evidence).Groups).Weight, 6); // about -3.47
    }

    [Fact]
    public void Fellegi_sunter_gives_no_weight_to_a_prerequisite_of_a_group_it_has_no_u_for()
    {
        var evidence = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Prerequisite, Exact, Strength.None),
        };
        Assert.Empty(FellegiSunter.Score(evidence).Groups);
    }

    [Fact]
    public void Fellegi_sunter_dob_u_is_multiplied_by_the_number_of_profile_dobs()
    {
        var hit = CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCases.GoldenCaseTests.Folder("GC-11"))).Hits[0];
        var dob = Assert.Single(FellegiSunter.Score(hit.Identity.Evidence, hit.Profile).Groups, g => g.Group == EvidenceGroup.DateOfBirth); // 1973 and 1972
        Assert.Equal(Math.Log2(0.91 * 50 / 2), dob.Weight, 6); // DOB m 0.91, LOW u 1/50 times two Profile DOBs
    }

    // Employment and document comparability.

    [Fact]
    public void Occupation_without_employer_is_not_comparable_and_keeps_gc_11_at_row_4()
    {
        var input = TxtCaseReader.Read(GoldenCases.GoldenCaseTests.Folder("GC-11"));
        var hit = CaseAnalyzer.Analyze(input).Hits[0];
        Assert.NotNull(input.Subject.Occupation);
        var profile = hit.Profile with { Roles = [new ProfileRole("業務經理", "和平商業銀行", new PartialDate(2020))] };
        var r = IdentityDecisionPolicy.Decide(input.Subject, profile);
        Assert.Equal((SubjectMissing, EvidenceBuilder.NotComparable),
            (r.Evidence[EvidenceGroup.Employment].Status, r.Evidence[EvidenceGroup.Employment].Detail));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));
    }

    [Fact]
    public void Different_organization_stays_uncertain_and_blocks_row_4()
    {
        var profile = Profile(new PartialDate(1980)) with { Roles = [new ProfileRole("總經理", "宏遠投資股份有限公司", new PartialDate(2015))] };
        var r = IdentityDecisionPolicy.Decide(Subject() with { Employments = [new Employment("和平商業銀行", null, null, null)] }, profile);
        Assert.Equal((Uncertain, "DIFFERENT_ORGANIZATION"), (r.Evidence[EvidenceGroup.Employment].Status, r.Evidence[EvidenceGroup.Employment].Detail));
        Assert.Equal((5, IdentityDecision.Review), (r.Stage3Row, r.Decision)); // the birth year still supports
    }

    [Fact]
    public void Document_of_another_type_does_not_block_row_4()
    {
        var r = IdentityDecisionPolicy.Decide(Subject() with { Document = new Document("TW_NATIONAL_ID", "A123456789", "TW") },
            Profile(new PartialDate(1980)) with { Documents = [new Document("PASSPORT", "300000001", "TW")] });
        Assert.Equal((Uncertain, EvidenceBuilder.NotComparable), (r.Evidence[EvidenceGroup.Document].Status, r.Evidence[EvidenceGroup.Document].Detail));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (r.Stage3Row, r.Decision));
    }

    // Gender conflict.

    private static readonly Document NationalId = new("TW_NATIONAL_ID", "A123456789", "TW");

    // User, 2026-11-28: the Profile's own gender opposite to the customer's is a validated hard conflict (NO_MATCH), downgraded
    // to REVIEW by HIGH or UNIQUE support or an unparseable Profile value; a gender stated next to the name in news never concludes.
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

    // Stated ages and adult-only titles.

    [Fact]
    public void Age_at_the_event_is_not_compared_with_the_report_date()
    {
        var r = IdentityDecisionPolicy.Decide(Subject(), Profile(), News("張文華時年30歲時涉嫌詐欺。"));
        Assert.Equal((Uncertain, ReasonCodes.AgeNotComparable), (r.Evidence[EvidenceGroup.StatedAge].Status, r.Evidence[EvidenceGroup.StatedAge].Detail));
        Assert.DoesNotContain(ReasonCodes.AgeDifferenceAtReport, r.ReasonCodes);
        Assert.Equal(30, StatedAges.FindStatedAge("張文華時年30歲時涉嫌詐欺。", ["張文華"]));
    }

    [Fact]
    public void Adult_only_titles_match_the_whole_title()
    {
        // Born 1980-05-20: 16 in 1997, when adulthood was 20.
        var marketing = IdentityDecisionPolicy.Decide(Subject(), Profile() with
        { Roles = [new ProfileRole("Director of Marketing", "Example Ltd", new PartialDate(1997, 1))] });
        Assert.Null(marketing.HardConflict);

        var director = IdentityDecisionPolicy.Decide(Subject(), Profile() with
        { Roles = [new ProfileRole("director", "Example Ltd", new PartialDate(1997, 1))] });
        Assert.Equal(ReasonCodes.ImpossibleRoleAtReportedEvent, director.HardConflict);
    }

    // Adulthood was 20 before 2023-01-01 and 18 since.
    [Theory]
    [InlineData(2003, 2022, 12, 31, ReasonCodes.ImpossibleRoleAtReportedEvent)] // 19 on the last day adulthood was 20
    [InlineData(2004, 2023, 1, 1, null)]                                         // 18 on the first day adulthood was 18
    public void Adult_only_titles_follow_the_adulthood_age_in_force_at_the_role_start(int born, int year, int month, int day, string? expected)
    {
        var r = IdentityDecisionPolicy.Decide(Subject(new PartialDate(born, 6, 1)), Profile() with
        { Roles = [new ProfileRole("董事", "宏遠投資股份有限公司", new PartialDate(year, month, day))] });
        Assert.Equal(expected, r.HardConflict);
    }
}
