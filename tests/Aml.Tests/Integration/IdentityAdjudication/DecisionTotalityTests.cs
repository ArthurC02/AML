using Aml.Core.Cases.Codes;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.IdentityAdjudication;

// docs/domain/identity-rules.md#outcomes (one of four decisions), docs/domain/case-and-explanation.md#codes (every code in the catalog)
[Integration(typeof(IdentityDecisionPolicy))]
public class DecisionTotalityTests
{
    private enum Kind { PersonAndPersonRecord, LegalPersonAndEntityRecord, PersonAndEntityRecord, LegalPersonAndPersonRecord }

    private enum Level { Agrees, Differs, Missing }

    private enum ProfileDob { Same, WithinTwoYears, MoreThanTwoYearsOff, Missing }

    private enum CustomerDob { Full, YearOnly, Missing }

    private enum News { None, StatedAgeAgrees, StatedAgeFar }

    private sealed record Cell(Kind Kind, string ProfileName, Level Gender, CustomerDob CustomerDob, ProfileDob ProfileDob, Level Nationality, Level Document, News News)
    {
        public override string ToString() =>
            $"{Kind}, profile name {ProfileName}, gender {Gender}, customer DOB {CustomerDob}, profile DOB {ProfileDob}, nationality {Nationality}, document {Document}, news {News}";
    }

    private static readonly string[] ProfileNames = ["張文華", "張文樺", "李大明"];

    private const string ValidId = "A123456789";
    private const string OtherValidId = "A124556788";
    private const string ValidNumber = "53917462";
    private const string OtherValidNumber = "24536817";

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
        var unknown = r.ReasonCodes.Where(code => CodeCatalog.Entries(code).Count == 0).ToList();
        return (r, !Enum.IsDefined(r.Decision) ? $"decision {(int)r.Decision}, expected one of {string.Join(", ", Enum.GetNames<IdentityDecision>())}"
            : r.ReasonCodes.Count == 0 ? $"{r.Decision} without a reason code, expected at least one"
            : unknown.Count > 0 ? $"{r.Decision} with reason codes not in CodeCatalog: {string.Join(", ", unknown)}"
            // screening-and-sources.md#leaning-of-a-review: only a PROBABLE_MATCH is strong without a concluding rule.
            : r.StrongWithoutConcludingRule && r.Decision != IdentityDecision.ProbableMatch ? $"{r.Decision} strong without a concluding rule, expected only a PROBABLE_MATCH"
            : null);
    }

    private static IdentityResult Decide(Cell c)
    {
        var legal = c.Kind is Kind.LegalPersonAndEntityRecord or Kind.LegalPersonAndPersonRecord;
        var entityRecord = c.Kind is Kind.LegalPersonAndEntityRecord or Kind.PersonAndEntityRecord;
        var withDocuments = c.Document != Level.Missing;
        var differs = c.Document == Level.Differs;
        PartialDate? customerDob = c.CustomerDob switch { CustomerDob.Full => new(1980, 5, 20), CustomerDob.YearOnly => new(1980), _ => null };
        IReadOnlyList<PartialDate> profileDobs = c.ProfileDob switch
        {
            ProfileDob.Same => [new(1980, 5, 20)],
            ProfileDob.WithinTwoYears => [new(1979, 5, 20)],
            ProfileDob.MoreThanTwoYearsOff => [new(1950, 1, 1)],
            _ => [],
        };
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, customerDob, ["TW"],
            withDocuments ? new Document("TW_NATIONAL_ID", ValidId) : null, null,
            legal && withDocuments ? new FieldValue(ValidNumber, ValueState.Present) : null, null, [], [], PartyType: legal ? "法人" : null);
        IReadOnlyList<Document>? documents = withDocuments
            ? [new Document("TW_NATIONAL_ID", differs ? OtherValidId : ValidId), new Document("REGISTRATION_NUMBER", differs ? OtherValidNumber : ValidNumber, "TW") { TypeAsWritten = "統一編號" }]
            : null;
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), c.Gender switch { Level.Agrees => Gender.Male, Level.Differs => Gender.Female, _ => null }, [c.ProfileName],
            profileDobs, c.Nationality switch { Level.Agrees => ["TW"], Level.Differs => ["JP"], _ => [] }, [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [], documents, RecordType: entityRecord ? "Entity" : "Person");
        IReadOnlyList<NewsItem> news = c.News == News.None ? []
            : [new NewsItem(new("1"), "DOC1", "標題", "某報", new PartialDate(2020, 1, 1), $"{c.ProfileName}（{(c.News == News.StatedAgeAgrees ? 39 : 60)}歲）涉嫌詐欺。")];
        return IdentityDecisionPolicy.Decide(s, p, news, new DateOnly(2026, 12, 3));
    }
}
