using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.SharedKernel.EvidenceGroup;
using static Aml.Tests.MatchWeightInputs;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(FellegiSunter), Rule = "match-weight-rules.md#match-weight")]
public class DefaultWeightTests
{
    private const Gender Male = Core.SharedKernel.Gender.Male;
    private static readonly IReadOnlyDictionary<string, FellegiSunterLevel> Levels = FellegiSunterParameters.Default.Levels;

    [Theory]
    [InlineData("Chang Wen-ming", "JP")]
    [InlineData("Chang Wen-hua", "TW")]
    public void The_default_set_has_the_measured_thresholds(string name, string country)
    {
        Assert.Equal((null, 23.61), (FellegiSunterParameters.Default.NoMatchAtOrBelow, FellegiSunterParameters.Default.MatchAtOrAbove));
        var r = DecideWith(FellegiSunterParameters.Default, WeighedCustomer(), ListPerson(name, country));
        Assert.Equal((IdentityDecision.Review, 6, "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER", "fs-synthetic-2-t1"),
            (r.Decision, r.Stage3Row, Codes(r), r.MatchWeight!.ParameterVersion));
    }

    public static TheoryData<string, Evidence, SourceProfile, double, double> Agreeing() => new()
    {
        { "NAME:EXACT", new(Name, Direction.Prerequisite, Exact), ListPerson("張文華", "TW") with { Gender = Male }, 1_141.8 / 23_373_283, 13.9702 },
        { "DATE_OF_BIRTH:DAY", new(DateOfBirth, Direction.Support, Exact, Strength.High), ListPerson(births: [Born, new(1981, 1, 1)]), 2 * Levels["DATE_OF_BIRTH:DAY"].U, 5.4945 },
        { "DATE_OF_BIRTH:YEAR", new(DateOfBirth, Direction.Support, Partial, Strength.Low), ListPerson(births: [new(1980), new(1981)]), 2 * Levels["DATE_OF_BIRTH:YEAR"].U, 3.2647 },
    };

    [Theory]
    [MemberData(nameof(Agreeing))]
    public void The_default_sets_agreeing_terms_keep_their_weight(string level, Evidence e, SourceProfile p, double u, double weight)
    {
        var m = Levels[level].M;
        var term = Assert.Single(FellegiSunter.Weigh(new Dictionary<EvidenceGroup, Evidence> { [e.Group] = e }, WeighedCustomer(Male) with { Names = ["張文華"] }, p).Terms);
        Assert.Equal((level, m, u, Math.Log2(m) - Math.Log2(u)), (term.Level, term.M, term.U!.Value, term.Weight));
        Assert.Equal(weight, Math.Round(term.Weight, 4));
    }

    [Fact]
    public void The_default_set_sums_the_weights_of_every_group_compared()
    {
        Evidence[] evidence =
        [
            new(Name, Direction.Prerequisite, Exact), new(EvidenceGroup.Gender, Direction.Prerequisite, Conflict), new(Nationality, Direction.Prerequisite, Exact),
            new(DateOfBirth, Direction.Support, Exact, Strength.Medium), new(EvidenceGroup.IdentityDocument, Direction.Conflict, Conflict), new(EvidenceGroup.Address, Direction.Neutral, Uncertain),
        ];
        var expected = Math.Log2(0.7840165721761884 / 0.2805881848580983) + Math.Log2(0.004346926102256262 / 0.13647381178206344) + Math.Log2(0.5174506828528073 / 0.9956803455723542);
        var s = WeighedCustomer() with { DateOfBirth = null, Nationalities = [] };
        var w = FellegiSunter.Weigh(evidence.ToDictionary(e => e.Group), s, ListPerson("Chang Wen-hua", "TW") with { Gender = Male });
        Assert.Equal(5, w.Terms.Count);
        Assert.Equal(expected, w.Total, 9);
    }
}
