using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// docs/domain/identity-rules.md#evidence-against-without-support, a row per cell of its table and the guards beside it.
/// Invented persons: the customer 張文華, a man born 1980-05-20, Taiwanese; the Profile 張文華 (or 張文懷), no birth date
/// unless the row gives one.
/// </summary>
[Unit(typeof(NoMatchByWeight), typeof(IdentityDecisionPolicy))]
public class EvidenceAgainstWithoutSupportTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly Document Passport = new("PASSPORT", "P1234567", "TW");
    private static readonly Document NationalId = new("TW_NATIONAL_ID", "A123456789");

    private static ScreenedSubject Customer() =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, Born, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(string name = "張文華", params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), null, [name], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem Item(string text) => new("1", null, "標題", "某報", new PartialDate(2026, 11, 20), text);

    [Theory]
    [InlineData("nothing comparable beside the name", IdentityDecision.Review, false)]
    [InlineData("only the name differs", IdentityDecision.Review, false)]
    [InlineData("one stated difference, no support", IdentityDecision.Review, true)]
    [InlineData("a difference beside LOW support", IdentityDecision.Review, false)]
    [InlineData("PROBABLE_MATCH", IdentityDecision.ProbableMatch, false)]
    [InlineData("the one-document guard closes the weight's NO_MATCH", IdentityDecision.Review, true)]
    [InlineData("a source-quality concern", IdentityDecision.Review, false)]
    [InlineData("suspect national IDs", IdentityDecision.Review, false)]
    [InlineData("the calendar pattern", IdentityDecision.Review, false)]
    [InlineData("scattered Profile birth dates", IdentityDecision.Review, false)]
    [InlineData("a zero-information difference only", IdentityDecision.Review, false)]
    // A death before account opening is a review note, not a source-quality concern.
    [InlineData("a death before account opening", IdentityDecision.Review, true)]
    [InlineData("a hard conflict", IdentityDecision.NoMatch, false)]
    [InlineData("MATCH", IdentityDecision.Match, false)]
    public void Only_a_REVIEW_with_a_difference_and_no_support_carries_the_note(string cell, IdentityDecision decision, bool noted)
    {
        NewsItem[] female = [Item("張文華（女）涉嫌詐欺。")];
        FellegiSunterParameters? set = null;
        var (s, p, news) = cell switch
        {
            "nothing comparable beside the name" => (Customer(), Profile() with { Citizenship = [] }, []),
            "only the name differs" => (Customer(), Profile("張文懷") with { Citizenship = [] }, []),
            "a difference beside LOW support" => (Customer(), Profile("張文華", new PartialDate(1980)), female),
            "PROBABLE_MATCH" => (Customer(), Profile("張文華", Born) with { Gender = Gender.Male }, []),
            "the one-document guard closes the weight's NO_MATCH" => (Customer(), Profile("張文懷"), [Item("張文懷（女，民國70年5月20日生）涉嫌詐欺。")]),
            "a source-quality concern" => (Customer(), Profile() with { Findings = [$"{Findings.Unparseable}:Address"] }, female),
            // Two valid national IDs on the Profile, one two positions from the customer's: a document conflict, not the gate's.
            "suspect national IDs" => (Customer() with { Document = NationalId }, Profile() with
            {
                Documents = [NationalId with { Number = "A123456798" }, NationalId with { Number = "A124556788" }],
            }, female),
            // Month and day agree, the year 11 apart: the ROC year read as 19xx.
            "the calendar pattern" => (Customer(), Profile("張文華", new PartialDate(1991, 5, 20)), female),
            "scattered Profile birth dates" => (Customer(), Profile("張文華", new PartialDate(1979), new PartialDate(1980), new PartialDate(1981)), female),
            // The default set does not weigh a differing nationality: its term is 0.
            "a zero-information difference only" => (Customer(), Profile() with { Citizenship = ["JP"] }, []),
            "a death before account opening" => (Customer() with { AccountOpenedOn = new PartialDate(2021, 1, 1) },
                Profile() with { DateOfDeath = new PartialDate(2020, 1, 1) }, female),
            "a hard conflict" => (Customer(), Profile() with { Gender = Gender.Female }, []),
            "MATCH" => (Customer() with { Document = Passport }, Profile() with { Documents = [Passport] }, []),
            _ => (Customer(), Profile(), female),
        };
        if (cell.StartsWith("the one-document guard", StringComparison.Ordinal))
            set = FellegiSunterParameters.Default with { Version = "fs-measured-lower", NoMatchAtOrBelow = -7.07 };

        var r = IdentityDecisionPolicy.Decide(s, p, news, matchWeight: set);

        Assert.Equal((decision, noted), (r.Decision, r.ReasonCodes.Contains(ReasonCodes.EvidenceAgainstWithoutSupport)));
        Assert.NotEqual(ReasonCodes.EvidenceAgainstWithoutSupport, r.ReasonCodes[0]);
        if (cell.StartsWith("the one-document guard", StringComparison.Ordinal)) Assert.Contains(ReasonCodes.FsWeightNegativesOneDocument, r.ReasonCodes);
    }
}
