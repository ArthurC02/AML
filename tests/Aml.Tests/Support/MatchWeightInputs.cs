using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests;

internal static class MatchWeightInputs
{
    internal static readonly FellegiSunterParameters Set = new FellegiSunterParameters
    {
        Version = "fs-test-1",
        NoMatchAtOrBelow = -6,
        MatchAtOrAbove = 10,
        Levels = new Dictionary<string, FellegiSunterLevel>
        {
            ["NAME:EXACT"] = new(0.8, 0.0125),
            ["NAME:PARTIAL_NEAR"] = new(0.2, 0.4),
            ["NAME:PARTIAL_FAR"] = new(0.1, 0.8),
            ["NATIONALITY:EXACT"] = new(0.8, 0.2),
            ["NATIONALITY:DIFFERENT"] = new(0.0125, 0.8),
            ["DATE_OF_BIRTH:YEAR"] = new(0.8, 0.1),
            ["DATE_OF_BIRTH:DAY"] = new(0.8, 0.0125),
            ["DOCUMENT:AGREES"] = new(0.8, 0.0125),
        },
    }.Validated();

    internal static readonly FellegiSunterParameters LowMatch = Set with { MatchAtOrAbove = 5, InformativeNegativeWeight = -2 };

    internal static readonly FellegiSunterParameters FactSet = Set with
    {
        NameFrequencyAsU = false,
        MatchAtOrAbove = 17,
        Levels = new Dictionary<string, FellegiSunterLevel>(Set.Levels)
        {
            ["GENDER:EXACT"] = new(0.8, 0.2),
            ["STATED_GENDER:AGREES"] = new(0.8, 0.2),
            ["STATED_AGE:AGREES"] = new(0.8, 0.2),
            ["STATED_BIRTH_DATE:AGREES"] = new(0.8, 0.1),
        },
    };

    internal static ScreenedSubject WeighedCustomer(Gender? gender = null) => PairInputs.Customer("Chang Wen-hua") with { Gender = gender };

    internal static SourceProfile ListPerson(string name = "Chang Wen-ming", string country = "JP", params PartialDate[] births) =>
        PairInputs.Listed(name) with { Gender = null, Citizenship = [country], DatesOfBirth = births };

    internal static IdentityResult DecideWith(FellegiSunterParameters set, ScreenedSubject s, SourceProfile p) =>
        IdentityDecisionPolicy.Decide(s, p, [], TestDates.AsOf, IdentityRules.Weighing(set));

    internal static string Codes(IdentityResult r) => string.Join(",", r.ReasonCodes);
}
