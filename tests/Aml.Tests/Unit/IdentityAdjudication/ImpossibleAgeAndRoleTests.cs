using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(HardConflictGate), typeof(TemporalConsistency))]
public class ImpossibleAgeAndRoleTests
{
    private static SourceProfile Serving(string title, PartialDate from, string organization = Org) => Listed() with { Roles = [new ProfileRole(title, organization, from)] };

    private static IdentityResult Decide(string born, SourceProfile p) => IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = Date(born) }, p);

    [Theory]
    [InlineData("2000-03-15", 14, true)]
    [InlineData("2000-03-15", 15, false)]
    [InlineData("2000-03", 14, false)]
    public void A_role_starting_before_the_14th_birthday_is_an_impossible_age(string born, int day, bool impossible)
    {
        var r = Decide(born, Serving("總經理", new(2014, 3, day)));
        Assert.Equal(impossible ? (NoMatch, ImpossibleAgeAtReportedEvent, null) : (Review, null, Stage3Rows.NoSupport), (r.Decision, r.HardConflict, r.Stage3Row));
        if (impossible) Assert.Equal([ImpossibleAgeAtReportedEvent], r.ReasonCodes);
        if (day == 15) Assert.Equal(TemporallyPlausible, r.Evidence[EvidenceGroup.TemporalRole].Detail);
        Assert.Equal(day == 14 ? 13 : 14, new PartialDate(2000, 3, 15).MaxAgeAt(new(2014, 3, day)));
    }

    [Theory]
    [InlineData("2000-03", "董事", "2010-01", null)]
    [InlineData("2000-03", "董事", "2016-01", null)]
    [InlineData("2000-03", "監察人", "2016-01", null)]
    [InlineData("2000-03", "Director", "2016-01", null)]
    [InlineData("2000-03-01", "董事", "2010-01", ImpossibleAgeAtReportedEvent)]
    [InlineData("2000-03-01", "董事", "2016-01", ImpossibleRoleAtReportedEvent)]
    [InlineData("2000-03-01", "監察人", "2016-01", ImpossibleRoleAtReportedEvent)]
    [InlineData("2000-03-01", "Director", "2016-01", ImpossibleRoleAtReportedEvent)]
    public void A_birth_date_to_the_month_never_fires_the_age_or_the_role_rule(string born, string title, string from, string? hard)
    {
        var r = Decide(born, Serving(title, Date(from)!.Value));
        Assert.Equal(hard, r.HardConflict);
        Assert.Equal(hard == ImpossibleAgeAtReportedEvent ? NoMatch : Review, r.Decision);
        Assert.Equal(hard is null ? Stage3Rows.NoSupport : null, r.Stage3Row);
    }

    [Theory]
    [InlineData("N/A", true)]
    [InlineData("", true)]
    [InlineData("Sample Trading Co.", false)]
    public void A_placeholder_organisation_makes_the_role_date_suspect(string organization, bool downgraded)
    {
        var r = Decide("1980-05-20", Serving("Director", new(1990, 1, 1), organization) with { Names = ["張文華", "Chang Wen-Hua"] });
        Assert.Equal((ImpossibleAgeAtReportedEvent, downgraded ? Review : NoMatch, downgraded), (r.HardConflict, r.Decision, r.ReasonCodes.Contains(SourceQualityDowngrade)));
    }

    private static readonly SourceProfile Director = Serving("董事", new(2010, 1));

    public static TheoryData<string, SourceProfile, bool> Records() => new()
    {
        { "a role with its organisation and month", Director, false },
        { "no organisation", Serving("董事", new(2010, 1), ""), true },
        { "a placeholder organisation", Serving("董事", new(2010, 1), "N/A"), true },
        { "the year only", Serving("董事", new(2010)), true },
        { "an unparseable Profile value", Director with { Findings = Found.Of("UNPARSEABLE:職位") }, true },
        { "a Profile birth date that makes the role as impossible", Director with { DatesOfBirth = [new(2000, 3, 1)] }, true },
        { "a Profile birth year that makes the role as impossible", Director with { DatesOfBirth = [new(2000)] }, true },
        { "an agreeing document", Director with { Identifications = [StatedId] }, true },
    };

    [Theory]
    [MemberData(nameof(Records))]
    public void Each_source_quality_concern_alone_downgrades_the_impossible_age(string record, SourceProfile p, bool downgraded)
    {
        var s = Customer() with { DateOfBirth = new PartialDate(2000, 3, 1), Identification = p.Identifications?[0] };
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((record, downgraded ? Review : NoMatch, ImpossibleAgeAtReportedEvent), (record, r.Decision, r.HardConflict));
        Assert.Equal(downgraded ? [ImpossibleAgeAtReportedEvent, SourceQualityDowngrade] : [ImpossibleAgeAtReportedEvent], r.ReasonCodes);
    }

    [Theory]
    [InlineData(19, true)]
    [InlineData(20, false)]
    public void A_role_the_profiles_own_birth_date_makes_younger_than_14_is_a_concern(int day, bool concern) =>
        Assert.Equal(concern, HardConflictGate.SourceQualityConcern(Serving("經理", new(2014, 5, day)) with { DatesOfBirth = [new PartialDate(2000, 5, 20)] }));

    [Theory]
    [InlineData(Strength.Medium, false)]
    [InlineData(Strength.High, true)]
    public void High_or_unique_support_is_a_concern(Strength strength, bool concern)
    {
        var birth = new Evidence(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, strength);
        Assert.Equal(concern, HardConflictGate.SourceQualityConcern(Listed(), new Dictionary<EvidenceGroup, Evidence> { [birth.Group] = birth }));
    }

    [Theory]
    [InlineData("UNPARSEABLE:第 3 列", true)]
    [InlineData("AMBIGUOUS:Citizenship", false)]
    public void Only_an_unparseable_finding_is_a_concern(string finding, bool concern) =>
        Assert.Equal(concern, HardConflictGate.SourceQualityConcern(Listed() with { Findings = Found.Of(finding) }));

    [Theory]
    [InlineData("董事", true)]
    [InlineData("董事長", true)]
    [InlineData("副董事長", true)]
    [InlineData("常務董事", true)]
    [InlineData("獨立董事", true)]
    [InlineData("監察人", true)]
    [InlineData(" director ", true)]
    [InlineData("Supervisor", true)]
    [InlineData("Director of Marketing", false)]
    [InlineData("經理", false)]
    public void Only_a_listed_adult_title_makes_a_minor_role_impossible(string title, bool impossible) =>
        Assert.Equal(impossible ? ImpossibleRoleAtReportedEvent : null, HardConflictGate.Check(Customer(), Serving(title, new(1999, 6, 1))));

    [Theory]
    [InlineData(2003, "2022-12-31", ImpossibleRoleAtReportedEvent)]
    [InlineData(2002, "2022-12-31", null)]
    [InlineData(2005, "2023-01-01", ImpossibleRoleAtReportedEvent)]
    [InlineData(2004, "2023-01-01", null)]
    public void Adult_only_titles_follow_the_adulthood_age_in_force_at_the_role_start(int born, string start, string? expected)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = new PartialDate(born, 6, 1) }, Serving("董事", Date(start)!.Value));
        Assert.Equal(expected, r.HardConflict);
    }

    [Theory]
    [InlineData("2015-01-01", "2026-03-01", ComparisonStatus.Uncertain, null, "最早事件時最多 11 歲")]
    [InlineData("2000-01-01", "2026-03-01", ComparisonStatus.Exact, TemporallyPlausible, "最早事件時最多 26 歲")]
    [InlineData("1980-05-20", "2026-05-20,1994-01-01", ComparisonStatus.Uncertain, null, "最早事件時最多 13 歲")]
    public void The_earliest_report_date_is_an_event_of_the_temporal_check(string born, string reported, ComparisonStatus status, string? detail, string note)
    {
        var e = EvidenceBuilder.TemporalEvidence(Customer() with { DateOfBirth = Date(born) }, Listed(), [.. Dates(reported).Select(on => News("x", on))])!;
        Assert.Equal((status, detail, note), (e.Status, e.Detail, e.Note));
    }

    [Fact]
    public void Without_an_event_there_is_no_temporal_evidence_and_with_one_it_is_among_the_groups()
    {
        var s = Customer() with { DateOfBirth = new PartialDate(2000, 1, 1) };
        Assert.Null(EvidenceBuilder.TemporalEvidence(s, Listed(), []));
        Assert.Equal(TemporallyPlausible, EvidenceBuilder.Build(s, Listed(), News("x"))[EvidenceGroup.TemporalRole].Detail);
    }
}
