using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Tests.MatchWeightInputs;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(MatchByWeight), typeof(NoMatchByWeight))]
public class MatchWeightTests
{
    private const string Near = "Chang Wen-huai";
    private const string Same = "Chang Wen-hua";
    private const string Base = "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER";
    private const string Against = "," + ReasonCodes.EvidenceAgainstWithoutSupport;
    private const string Partly = "PARTIAL_SUPPORT_ONLY";
    private const string PartlyOneSided = Partly + ",NO_BILATERAL_DIRECT_IDENTIFIER";
    private const string Weighed = "FS_WEIGHT_NO_MATCH,";
    private const string Unique = "UNIQUE_IDENTIFIER_AGREEMENT";

    private static readonly PartialDate Year = new(1980);
    private static readonly PartialDate[] Scattered = [new(1979), Born, new(1981)];
    private static readonly PartialDate ElevenYearsOff = new(1991, 5, 20);
    private static readonly PartyIdentification Passport = new("PASSPORT", "P1234567", "TW");
    private static readonly ScreenedSubject Subject = WeighedCustomer();
    private static readonly ScreenedSubject Holder = Subject with { Identification = Passport };
    private static readonly ScreenedSubject Citizen = Subject with { Identification = NationalId };
    private static readonly SourceProfile Far = ListPerson();

    private static SourceProfile Held(string name, params PartialDate[] births) => ListPerson(name, "TW", births) with { Identifications = [Passport] };

    private static PartyIdentification Id(string number) => NationalId with { Number = number };

    public static TheoryData<string, ScreenedSubject, SourceProfile, FellegiSunterParameters, IdentityDecision, int?, string> NoMatchPairs() => new()
    {
        { "concludes", Subject, Far, Set, NoMatch, 6, Weighed + Base },
        { "total below, one informative negative", Subject, Far, Set with { InformativeNegativeWeight = -4 }, Review, 6, Base + Against },
        { "two negatives, one at the cut-off", Subject, Far, Set with { InformativeNegativeWeight = -3 }, NoMatch, 6, Weighed + Base },
        { "two negatives, total above the threshold", Subject, Far, Set with { NoMatchAtOrBelow = -10 }, Review, 6, Base + Against },
        { "MEDIUM support", Subject, ListPerson(births: new PartialDate(1980, 5)), Set, Review, 5, PartlyOneSided },
        { "LOW support only", Subject, ListPerson(births: Year), Set, NoMatch, 5, Weighed + PartlyOneSided },
        { "source-quality concern", Subject, Far with { Findings = Found.Of("UNPARSEABLE:Date of Birth") }, Set, Review, 6, Base },
        { "an unparseable address", Subject, Far with { Findings = Found.Of("UNPARSEABLE:Address") }, Set, Review, 6, Base },
        { "suspect national IDs", Citizen, Far with { Identifications = [Id("A123456798"), Id("A124556788")] }, Set, Review, 1, "DOCUMENT_IDENTITY_CONFLICT,SOURCE_QUALITY_DOWNGRADE" },
        { "calendar pattern", Subject, ListPerson(births: ElevenYearsOff), Set, Review, 6, "NO_NON_PREREQUISITE_SUPPORT,DOB_CALENDAR_YEAR_PATTERN" },
        { "scattered birth dates", Subject, ListPerson(births: [new(1979), Year, new(1981)]), Set, Review, 6, Base },
        { "a gate rule fires", WeighedCustomer(Gender.Male), Far with { Gender = Gender.Female }, Set, NoMatch, null, "GENDER_CONFLICT" },
        { "blocking HIGH: MEDIUM support", Subject, ListPerson(births: new PartialDate(1980, 5)), Set with { NoMatchBlockingSupport = Strength.High }, NoMatch, 5, Weighed + PartlyOneSided },
        { "blocking LOW: LOW support", Subject, ListPerson(births: Year), Set with { NoMatchBlockingSupport = Strength.Low }, Review, 5, PartlyOneSided },
    };

    public static TheoryData<string, ScreenedSubject, SourceProfile, FellegiSunterParameters, IdentityDecision, int?, string> MatchPairs() => new()
    {
        { "a full birth date", Subject, ListPerson(Near, "TW", Born), LowMatch, Match, null, "FS_WEIGHT_MATCH," + Partly },
        { "no MATCH threshold", Subject, ListPerson(Near, "TW", Born), LowMatch with { MatchAtOrAbove = null }, Review, 5, Partly },
        { "a negative term at the cut-off", Subject, ListPerson(Near, "TW", Born), LowMatch with { InformativeNegativeWeight = -1 }, Review, 5, Partly },
        { "a suspect source record", Subject, ListPerson(Near, "TW", Born) with { Findings = Found.Of("UNPARSEABLE:Address") }, LowMatch, Review, 5, Partly },
        { "source-quality concern beside the same name", Subject, ListPerson(Same, "TW", Born) with { Findings = Found.Of("UNPARSEABLE:Date of Birth") }, Set, Review, 5, Partly },
        { "an unsettled document", Citizen, ListPerson(Near, "TW", Born) with { Identifications = [Id("A124556788")], OtherIdentifiers = [new("Reference", NationalId.Number)] }, LowMatch, Review, 5, Partly },
        { "the direct name and birth match declined", Subject, ListPerson(Same, "TW", Born), Set, Review, 5, Partly + ",DIRECT_NAME_BIRTH_NOT_MET" },
        { "only prerequisites agree", Subject, ListPerson(Same, "TW"), Set with { MatchAtOrAbove = 5 }, Review, 6, Base },
        { "a passport beside a near name", Holder, Held(Near), LowMatch, Match, null, "FS_WEIGHT_MATCH," + Unique },
        { "scattered birth dates", Holder, Held(Near, Scattered), LowMatch, ProbableMatch, 2, Unique },
        { "calendar pattern", Holder, Held(Same, ElevenYearsOff), Set, ProbableMatch, 2, Unique + ",DOB_CALENDAR_YEAR_PATTERN" },
        { "death before account opening", Holder with { AccountOpenedOn = new(2021, 1, 1) }, Held(Same) with { DateOfDeath = new(2020, 1, 1) }, Set, ProbableMatch, 2, Unique + ",DEATH_BEFORE_ACCOUNT_OPENING" },
        { "direct document match", Holder, Held(Same), Set, Match, null, "DIRECT_DOCUMENT_MATCH," + Unique },
        { "support HIGH: a birth year", Subject, ListPerson(Same, "TW", Year), Set, Review, 5, PartlyOneSided },
        { "support UNIQUE: a full birth date", Subject, ListPerson(Same, "TW", Born), Set with { MatchSupportStrength = Strength.Unique }, Review, 5, Partly },
        { "discriminating DOCUMENT only: a full birth date", Subject, ListPerson(Same, "TW", Born), Set with { DiscriminatingGroups = [EvidenceGroup.Document] }, Review, 5, Partly },
    };

    [Theory]
    [MemberData(nameof(NoMatchPairs))]
    [MemberData(nameof(MatchPairs))]
    public void The_weight_concludes_only_under_its_guards(string pair, ScreenedSubject s, SourceProfile p, FellegiSunterParameters set, IdentityDecision decision, int? row, string codes)
    {
        var r = DecideWith(set, s, p);
        Assert.Equal((pair, decision, row, codes), (pair, r.Decision, r.Stage3Row, Codes(r)));
        Assert.Equal((codes == "GENDER_CONFLICT" ? codes : null, "fs-test-1"), (r.HardConflict, r.MatchWeight?.ParameterVersion));
    }

    [Theory]
    [InlineData("公司", "Person")]
    [InlineData("個人", "Organization")]
    public void An_entity_on_either_side_is_decided_as_without_the_weight_and_carries_none(string partyType, string recordType)
    {
        var (s, p) = (Subject with { PartyType = partyType }, Far with { RecordType = recordType });
        var (r, without) = (DecideWith(Set, s, p), DecideWith(FellegiSunterParameters.Default, s, p));
        Assert.Equal((without.Decision, without.Stage3Row, Codes(without)), (r.Decision, r.Stage3Row, Codes(r)));
        if (recordType == "Organization") Assert.Equal((Review, null, "NON_PERSON_SUBJECT_REVIEW"), (r.Decision, r.Stage3Row, Codes(r)));
        Assert.DoesNotContain(ReasonCodes.FsWeightNoMatch, r.ReasonCodes);
        Assert.Null(r.MatchWeight);
    }

    private static FellegiSunterParameters AtTotal(double total, string level, double termWeight, Dictionary<string, FellegiSunterLevel> others, Func<FellegiSunterParameters, double> totalOf)
    {
        var u = 0.5 / Math.Pow(2, termWeight);
        for (var i = 0; i < 64; i++)
        {
            var set = FellegiSunterParameters.Default with
            {
                Version = "fs-measured-thresholds",
                NoMatchAtOrBelow = -7.07,
                NameFrequencyAsU = false,
                Levels = new Dictionary<string, FellegiSunterLevel>(others) { [level] = new(0.5, u) },
            };
            var got = totalOf(set);
            if (got == total) return set;
            u = got > total ? Math.BitIncrement(u) : Math.BitDecrement(u);
        }
        throw new InvalidOperationException($"No u gives the total {total}.");
    }

    [Theory]
    [InlineData(23.61, Match, null, "FS_WEIGHT_MATCH," + Partly)]
    [InlineData(23.60, Review, 5, Partly)]
    [InlineData(-7.07, NoMatch, 6, Weighed + Base)]
    [InlineData(-7.06, Review, 6, Base + Against)]
    public void The_default_thresholds_conclude_at_and_beyond_their_values(double total, IdentityDecision decision, int? row, string codes)
    {
        var p = total > 0 ? ListPerson(Near, "TW", Born) : Far;
        double TotalOf(FellegiSunterParameters set) => DecideWith(set, Subject, p).MatchWeight!.Total;
        var set = total > 0
            ? AtTotal(total, "DATE_OF_BIRTH:DAY", total, [], TotalOf)
            : AtTotal(total, "NAME:PARTIAL_FAR", total + 6, new() { ["NATIONALITY:DIFFERENT"] = new(0.0125, 0.8) }, TotalOf);
        var r = DecideWith(set, Subject, p);
        Assert.Equal((decision, row, codes), (r.Decision, r.Stage3Row, Codes(r)));
    }

    [Fact]
    public void Above_the_default_match_threshold_a_failing_guard_leaves_the_row()
    {
        var p = ListPerson("Chang Wen-ming", "TW", Born);
        var set = AtTotal(27, "DATE_OF_BIRTH:DAY", 30, new() { ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8), ["NAME:PARTIAL_FAR"] = new(0.1, 0.8) },
            tried => DecideWith(tried, Subject, p).MatchWeight!.Total);
        Assert.All([set, set with { NoMatchAtOrBelow = null, MatchAtOrAbove = null }], used =>
        {
            var r = DecideWith(used, Subject, p);
            Assert.Equal((Review, 5, Partly), (r.Decision, r.Stage3Row, Codes(r)));
        });
    }

    [Fact]
    public void An_agreeing_birth_year_whose_u_passes_m_weighs_zero_and_concludes_nothing()
    {
        var set = new FellegiSunterParameters
        {
            Version = "fs-review-2",
            NoMatchAtOrBelow = -3.5,
            InformativeNegativeWeight = -0.5,
            Levels = new Dictionary<string, FellegiSunterLevel> { ["DATE_OF_BIRTH:YEAR"] = new(0.2, 0.2), ["NAME:PARTIAL_NEAR"] = new(0.1, 0.8) },
        }.Validated();
        var r = DecideWith(set, Subject, ListPerson(Near, "TW", Year, new PartialDate(1981)));
        Assert.Equal((Review, 5, PartlyOneSided), (r.Decision, r.Stage3Row, Codes(r)));
        Assert.Contains(new MatchWeightTerm("DATE_OF_BIRTH:YEAR", 0.2, 0.4, 0), r.MatchWeight!.Terms);
        Assert.Equal(-3, r.MatchWeight.Total, 12);
    }

    [Theory]
    [InlineData("負責人張文華（男）涉嫌", "STATED_GENDER")]
    [InlineData("負責人張文華（45歲）涉嫌", "STATED_AGE")]
    public void A_news_value_restating_a_compared_field_does_not_reach_the_match_threshold(string text, string restating)
    {
        var p = ListPerson(Same, "TW", Born) with { Names = [Same, "張文華"], Gender = Gender.Male };
        var r = IdentityDecisionPolicy.Decide(WeighedCustomer(Gender.Male), p, [News(text)], TestDates.AsOf, new(matchWeight: FactSet));
        Assert.Equal((ProbableMatch, 4), (r.Decision, r.Stage3Row));
        Assert.Equal(16, r.MatchWeight!.Total, 12);
        Assert.Contains(r.MatchWeight.Terms, t => t.Level.StartsWith(restating + ":", StringComparison.Ordinal) && t.Weight == 0 && t.Restates is not null);
    }
}
