using Aml.Core.Cases.Codes;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Integration.IdentityAdjudication;

[Integration(typeof(IdentityDecisionPolicy), Rule = "identity-rules.md#outcomes")]
public class DecisionTotalityTests
{
    private enum Kind { PersonAndPersonRecord, LegalPersonAndEntityRecord, PersonAndEntityRecord, LegalPersonAndPersonRecord }

    private enum Level { Agrees, Differs, Missing }

    private enum ProfileDob { Same, WithinTwoYears, MoreThanTwoYearsOff, Missing }

    private enum CustomerDob { Full, YearOnly, Missing }

    private enum News { None, StatedAgeAgrees, StatedAgeFar }

    private sealed record Cell(Kind Kind, string ProfileName, Level Gender, CustomerDob CustomerDob, ProfileDob ProfileDob, Level Nationality, Level Document, News News)
    {
        public bool WithIdentifications => Document != Level.Missing;

        public override string ToString() =>
            $"{Kind}, profile name {ProfileName}, gender {Gender}, customer DOB {CustomerDob}, profile DOB {ProfileDob}, nationality {Nationality}, document {Document}, news {News}";
    }

    private static readonly string[] ProfileNames = ["張文華", "張文樺", "李大明"];

    [Fact]
    public void The_identity_decision_is_total_one_defined_decision_with_catalogued_reasons()
    {
        var space = (from kind in Enum.GetValues<Kind>()
                     from name in ProfileNames
                     from gender in Enum.GetValues<Level>()
                     from customerDob in Enum.GetValues<CustomerDob>()
                     from profileDob in Enum.GetValues<ProfileDob>()
                     from nationality in Enum.GetValues<Level>()
                     from document in Enum.GetValues<Level>()
                     from news in Enum.GetValues<News>()
                     select new Cell(kind, name, gender, customerDob, profileDob, nationality, document, news)).ToList();
        var outcomes = space.Select(c => (Cell: c, Outcome: Run(c))).ToList();
        var violation = outcomes.FirstOrDefault(x => x.Outcome.Problem is not null);
        Assert.True(violation.Outcome.Problem is null, $"{violation.Cell}: {violation.Outcome.Problem}");
        Assert.Equal(11664, space.Count);
        Assert.Equal(Enum.GetValues<IdentityDecision>(), outcomes.Select(x => x.Outcome.Result!.Decision).Distinct().Order());
    }

    private static (IdentityResult? Result, string? Problem) Run(Cell c)
    {
        IdentityResult r;
        try
        {
            r = Decide(c);
        }
        catch (Exception ex)
        {
            return (null, $"threw {ex.GetType().Name}: {ex.Message}; expected one of {string.Join(", ", Enum.GetNames<IdentityDecision>())}");
        }
        return (r, Problem(r));
    }

    private static string? Problem(IdentityResult r)
    {
        if (!Enum.IsDefined(r.Decision)) return $"decision {(int)r.Decision}, expected one of {string.Join(", ", Enum.GetNames<IdentityDecision>())}";
        if (r.ReasonCodes.Count == 0) return $"{r.Decision} without a reason code, expected at least one";
        var unknown = r.ReasonCodes.Where(code => CodeCatalog.Table.Entries(code).Count == 0).ToList();
        if (unknown.Count > 0) return $"{r.Decision} with reason codes not in CodeCatalog: {string.Join(", ", unknown)}";
        return r.StrongWithoutConcludingRule && r.Decision != IdentityDecision.ProbableMatch ? $"{r.Decision} strong without a concluding rule, expected only a PROBABLE_MATCH" : null;
    }

    private static IdentityResult Decide(Cell c) => IdentityDecisionPolicy.Decide(Subject(c), Profile(c), Articles(c));

    private static ScreenedSubject Subject(Cell c)
    {
        var legal = c.Kind is Kind.LegalPersonAndEntityRecord or Kind.LegalPersonAndPersonRecord;
        return PairInputs.Customer() with
        {
            DateOfBirth = c.CustomerDob switch { CustomerDob.Full => PairInputs.Born, CustomerDob.YearOnly => new(1980), _ => null },
            Identification = c.WithIdentifications ? PairInputs.NationalId : null,
            TaxId = legal && c.WithIdentifications ? EntityInputs.Number : null,
            PartyType = legal ? "法人" : null,
        };
    }

    private static SourceProfile Profile(Cell c)
    {
        return PairInputs.Listed(c.ProfileName) with
        {
            Gender = c.Gender switch { Level.Agrees => Gender.Male, Level.Differs => Gender.Female, _ => null },
            DatesOfBirth = c.ProfileDob switch
            {
                ProfileDob.Same => [PairInputs.Born],
                ProfileDob.WithinTwoYears => [new(1979, 5, 20)],
                ProfileDob.MoreThanTwoYearsOff => [new(1950, 1, 1)],
                _ => [],
            },
            Citizenship = c.Nationality switch { Level.Agrees => ["TW"], Level.Differs => ["JP"], _ => [] },
            Identifications = c.Document switch
            {
                Level.Agrees => [PairInputs.NationalId, EntityInputs.Registration(EntityInputs.Number)],
                Level.Differs => [new("TW_NATIONAL_ID", "A124556788"), EntityInputs.Registration(EntityInputs.OtherNumber)],
                _ => null,
            },
            RecordType = c.Kind is Kind.LegalPersonAndEntityRecord or Kind.PersonAndEntityRecord ? "Entity" : "Person",
        };
    }

    private static IReadOnlyList<NewsItem> Articles(Cell c)
    {
        if (c.News == News.None) return [];
        var age = c.News == News.StatedAgeAgrees ? 39 : 60;
        return [PairInputs.News($"{c.ProfileName}（{age}歲）涉嫌詐欺。", new(2020, 1, 1))];
    }
}
