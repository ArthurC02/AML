using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(EvidenceBuilder), typeof(RealDates), Rule = "identity-rules.md#birth-date-tolerance")]
public class BirthDateRuleTests
{
    private const string FullDobConflict = "FULL_DOB_CONFLICT";
    private const string DobConflict = "DOB_CONFLICT";
    private const string DobAgreesWithinTolerance = "DOB_AGREES_WITHIN_TOLERANCE";
    private const string BirthYearMatchFullDateNotComparable = "BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE";
    private const string DobCalendarYearPattern = "DOB_CALENDAR_YEAR_PATTERN";

    private static ScreenedSubject BornOn(string? born) => Customer() with { DateOfBirth = Date(born) };

    [Theory]
    [InlineData("1980/5/20", "1980/5/20", Direction.Support, Exact, Strength.High, null, ProbableMatch)]
    [InlineData("1980/5/20", "1980/5/21", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("1980/5/20", "1982/5/20", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("1980/5/20", "1982/5/21", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1982/5/21", "1980/5/20", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1980", "1982", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("1980", "1983", Direction.Conflict, Conflict, Strength.None, DobConflict, NoMatch)]
    [InlineData("1980/5", "1980", Direction.Support, Partial, Strength.Low, BirthYearMatchFullDateNotComparable, ProbableMatch)]
    [InlineData("1980/5/20", "1982/5", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("1980/5/20", "1982/6", Direction.Conflict, Conflict, Strength.None, DobConflict, NoMatch)]
    [InlineData("1980/5/20", "1982", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("2000/2/29", "2002/2/28", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("2000/2/29", "2002/3/1", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1998/3/1", "2000/2/29", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("1998/2/28", "2000/2/29", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1970/1/1", "1995/5/20", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1977/12/31", "1975/1/1", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1977/12/31", "1975", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData(null, "1950/1/1", Direction.Neutral, SubjectMissing, Strength.None, null, Review)]
    [InlineData("1980/5/20", "", Direction.Neutral, ProfileMissing, Strength.None, null, Review)]
    [InlineData("1970/6/1", "1970/5/1,1970", Direction.Support, Partial, Strength.Low, DobAgreesWithinTolerance, ProbableMatch)]
    [InlineData("1973/6/1", "1970/5/1,1970", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1981/3/5", "1970/3/5", Direction.Neutral, Uncertain, Strength.None, DobCalendarYearPattern, Review)]
    [InlineData("1970/3/5", "1981/3/5", Direction.Neutral, Uncertain, Strength.None, DobCalendarYearPattern, Review)]
    [InlineData("1981/3/5", "1950/1/1,1970/3/5", Direction.Neutral, Uncertain, Strength.None, DobCalendarYearPattern, Review)]
    [InlineData("1981/3/5", "1970/3/6", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1981/3/5", "1971/3/5", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1981/3/5", "1969/3/5", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    [InlineData("1981/3/5", "1970/3", Direction.Conflict, Conflict, Strength.None, DobConflict, NoMatch)]
    [InlineData("1981/3/5", "1970", Direction.Conflict, Conflict, Strength.None, DobConflict, NoMatch)]
    [InlineData("1981/3", "1970/3/5", Direction.Conflict, Conflict, Strength.None, DobConflict, NoMatch)]
    [InlineData("1981/3/5", "1970/3/6,1971", Direction.Conflict, Conflict, Strength.None, FullDobConflict, NoMatch)]
    public void Birth_dates_agree_within_two_years_conflict_beyond_and_stay_open_on_the_calendar_pattern(string? own, string listed,
        Direction direction, ComparisonStatus status, Strength strength, string? detail, IdentityDecision decision)
    {
        var (s, p) = (BornOn(own), ListedBorn(Dates(listed)));
        var e = EvidenceBuilder.DateOfBirthEvidence(s, p);
        Assert.Equal((direction, status, strength, detail), (e.Direction, e.Status, e.Strength, e.Detail));
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((decision, direction == Direction.Conflict ? detail : null), (r.Decision, r.HardConflict));
        Assert.Equal(decision switch { ProbableMatch => 4, Review => 6, _ => null }, r.Stage3Row);
        if (detail == DobCalendarYearPattern) Assert.DoesNotContain(r.MatchWeight!.Terms, t => t.Level.StartsWith("DATE_OF_BIRTH:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("1980-05-20", "1982-05-20", "客戶 1980-05-20、名單 1982-05-20，相差 730 天，未逾 2 年，依出生日期容許規則視為相符")]
    [InlineData("1980-05-20", "1982", "客戶 1980-05-20、名單 1982，出生年相差 2 年，未逾 2 年，依出生日期容許規則視為相符")]
    [InlineData("1981-03-05", "1970-03-05", "客戶 1981-03-05、名單 1970-03-05，出生年恰相差 11 年而月日相同，符合紀年換算錯誤（民國紀年誤植）的樣態；未自動判定，請覆核")]
    [InlineData("1981-03-05", "1992-03-05,1970-03-05", "客戶 1981-03-05、名單 1970-03-05，出生年恰相差 11 年而月日相同，符合紀年換算錯誤（民國紀年誤植）的樣態；未自動判定，請覆核")]
    public void The_note_names_both_dates_and_how_far_apart_they_are(string own, string listed, string note) =>
        Assert.Equal(note, EvidenceBuilder.DateOfBirthEvidence(BornOn(own), ListedBorn(Dates(listed))).Note);

    [Fact]
    public void Scattered_profile_dates_with_one_fitting_the_calendar_pattern_give_no_contrast()
    {
        var (s, p) = (BornOn("1981/3/5"), ListedBorn(Dates("1950/1/1,1970/3/5")));
        Assert.Empty(DecisionContrast.Of(IdentityDecisionPolicy.Decide(s, p), new(s, p, [], TestDates.AsOf)));
    }

    [Fact]
    public void A_far_birth_date_stated_in_news_beside_the_calendar_pattern_does_not_conclude()
    {
        var r = IdentityDecisionPolicy.Decide(BornOn("1981/3/5"), ListedBorn(new PartialDate(1970, 3, 5)), News("張文華（1950年1月1日生）"));
        Assert.Equal((Review, Stage3Rows.Conflict, null), (r.Decision, r.Stage3Row, r.HardConflict));
        Assert.Equal([NewsBirthDateDifference, DobCalendarYearPattern], r.ReasonCodes);
    }

    [Theory]
    [InlineData("1980,1982", 4, Strength.Low, BirthYearMatchFullDateNotComparable)]
    [InlineData("1980,1983", 6, Strength.None, Findings.ProfileMultipleDob)]
    [InlineData("1979,1980,1981", 6, Strength.None, Findings.ProfileMultipleDob)]
    public void Agreeing_with_one_of_scattered_profile_dates_is_no_support(string listed, int row, Strength strength, string detail)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), ListedBorn(Dates(listed)));
        var e = r.Evidence[EvidenceGroup.DateOfBirth];
        Assert.Equal((row, Partial, strength, strength == Strength.Low, detail), (r.Stage3Row, e.Status, e.Strength, e.IsSupport, e.Detail));
    }

    [Theory]
    [InlineData("1970/1/2,1975/1/1", Review)]
    [InlineData("1970/1/2", NoMatch)]
    public void A_conflict_with_all_of_scattered_profile_dates_is_downgraded_to_review(string listed, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), ListedBorn(Dates(listed)));
        Assert.Equal((FullDobConflict, decision, decision == Review), (r.HardConflict, r.Decision, r.ReasonCodes.Contains(SourceQualityDowngrade)));
    }

    [Theory]
    [InlineData("UNPARSEABLE:性別", NoMatch)]
    [InlineData("UNPARSEABLE:證件號碼", NoMatch)]
    [InlineData("UNPARSEABLE:Date of Birth", Review)]
    public void A_gender_or_document_that_is_no_value_does_not_downgrade_the_conflict(string finding, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), ListedBorn(new PartialDate(1950, 3, 12)) with { Findings = Found.Of(finding) });
        Assert.Equal((decision, FullDobConflict), (r.Decision, r.HardConflict));
    }

    [Theory]
    [InlineData("PASSPORT", "P00123456", "TW", "P00654321", NoMatch, new[] { FullDobConflict })]
    [InlineData("PASSPORT", "P00123456", "TW", "P00123456", Review, new[] { FullDobConflict, SourceQualityDowngrade })]
    [InlineData("TW_NATIONAL_ID", "A123456789", null, "A123456789", Review, new[] { FullDobConflict, SourceQualityDowngrade })]
    public void The_conflict_comes_before_a_document_conflict_and_is_held_by_an_agreeing_document(string type, string number, string? country, string listedNumber,
        IdentityDecision decision, string[] reasons)
    {
        var p = ListedBorn(new PartialDate(1982, 5, 21)) with { Identifications = [new(type, listedNumber, "TW")] };
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = new(type, number, country) }, p);
        Assert.Equal((null, decision, FullDobConflict), (r.Stage3Row, r.Decision, r.HardConflict));
        Assert.Equal(reasons, r.ReasonCodes);
    }

    private static readonly DateOnly AsOf = new(2026, 12, 1);
    private static readonly PartialDate Later = new(2026, 12, 31);
    private const string Nothing = NoNonPrerequisiteSupport + "," + NoBilateralDirectIdentifier;
    private const string Downgraded = FullDobConflict + "," + SourceQualityDowngrade;

    public static TheoryData<string, ScreenedSubject, SourceProfile, string, string> NotDates() => new()
    {
        { "customer birth 1900-01-01", BornOn("1900-01-01"), Listed(), Nothing, "" },
        { "Profile birth 1900-01-01", Customer(), ListedBorn([.. PartialDate.ParseAll("1900-01-01") ?? []]), Nothing, "" },
        { "Profile birth 2099-01-01", Customer(), ListedBorn(new PartialDate(2099, 1, 1)), Nothing, "DATE_AFTER_ANALYSIS_DATE:datesOfBirth" },
        { "death on 2099-01-01", Customer(), Listed() with { DateOfDeath = new(2099, 1, 1) }, Nothing, "DATE_AFTER_ANALYSIS_DATE:dateOfDeath" },
        { "account opened the day before the analysis", Customer() with { AccountOpenedOn = new(2026, 11, 30) }, Listed() with { DateOfDeath = new(2026, 11, 15) },
            "NO_NON_PREREQUISITE_SUPPORT,DEATH_BEFORE_ACCOUNT_OPENING,NO_BILATERAL_DIRECT_IDENTIFIER", "" },
        { "customer birth after the analysis",Customer() with { DateOfBirth = Later }, Listed(), Nothing, "DATE_AFTER_ANALYSIS_DATE:dateOfBirth" },
        { "Profile birth after the analysis", Customer(), ListedBorn(Later), Nothing, "DATE_AFTER_ANALYSIS_DATE:datesOfBirth" },
        { "Profile birth 9999-12-31", Customer(), ListedBorn(new PartialDate(9999, 12, 31)), Nothing, "UNPARSEABLE:datesOfBirth" },
        { "Profile birth 0001-01-01", Customer(), ListedBorn(new PartialDate(1, 1, 1)), Nothing, "UNPARSEABLE:datesOfBirth" },
        { "death on 1900-01-01", Customer(), Listed() with { DateOfDeath = new(1900, 1, 1) }, Nothing, "UNPARSEABLE:dateOfDeath" },
        { "death after the analysis", Customer(), Listed() with { DateOfDeath = Later }, Nothing, "DATE_AFTER_ANALYSIS_DATE:dateOfDeath" },
        { "account opened after the analysis", Customer() with { AccountOpenedOn = Later }, Listed() with { DateOfDeath = new(2026, 11, 15) }, Nothing, "DATE_AFTER_ANALYSIS_DATE:accountOpenedOn" },
        { "Profile birth after its death", Customer(), ListedBorn(new PartialDate(2020, 1, 1)) with { DateOfDeath = new(1990, 1, 1) }, Downgraded, "FIELD_CONFLICT:Date of Death" },
        { "deaths that differ", Customer(), ListedBorn(new PartialDate(1950, 1, 1)) with { Findings = Found.Of("AMBIGUOUS:Date of Death") }, Downgraded, "" },
    };

    [Theory]
    [MemberData(nameof(NotDates))]
    public void A_date_that_is_not_a_date_is_missing_with_a_finding(string cell, ScreenedSubject s, SourceProfile p, string reasons, string findings)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, [], AsOf);
        Assert.Equal((cell, Review, reasons == Downgraded ? FullDobConflict : null, reasons, findings),
            (cell, r.Decision, r.HardConflict, string.Join(",", r.ReasonCodes), string.Join(",", r.Findings ?? [])));
    }

    [Fact]
    public void A_report_date_that_is_no_date_leaves_the_stated_age_uncompared_with_a_finding()
    {
        var r = IdentityDecisionPolicy.Decide(Customer(), Listed(), [News("張文華（45歲）涉嫌詐欺。", new PartialDate(1900, 1, 1))], AsOf);
        Assert.Equal((Review, null, Nothing), (r.Decision, r.HardConflict, string.Join(",", r.ReasonCodes)));
        Assert.Equal(["UNPARSEABLE:publishedOn"], r.Findings);
    }

    [Theory]
    [InlineData("1989", "1990", true)]
    [InlineData("1991", "1990", false)]
    [InlineData("1990-04", "1990-05", true)]
    [InlineData("1990-06", "1990-05", false)]
    [InlineData("1990", "1990-06", false)]
    [InlineData("1990-05-01", "1990-05-02", true)]
    [InlineData("1990-05-02", "1990-05-01", false)]
    [InlineData("1990-05-01", "1990-05-01", false)]
    [InlineData("1990-05", "1990-05-03", false)]
    [InlineData("1990-05-01", "1990-05", false)]
    public void Before_holds_only_when_every_date_one_can_be_precedes_every_date_the_other_can(string one, string other, bool before) =>
        Assert.Equal(before, Date(one)!.Value.IsBefore(Date(other)!.Value));
}
