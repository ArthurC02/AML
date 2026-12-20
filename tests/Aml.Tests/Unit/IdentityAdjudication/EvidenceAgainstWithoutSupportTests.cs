using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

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

    private static NewsItem Item(string text) => new(new("1"), null, "標題", "某報", new PartialDate(2026, 11, 20), text);

    private static readonly NewsItem[] Female = [Item("張文華（女）涉嫌詐欺。")];

    private static readonly FellegiSunterParameters LowerThreshold = FellegiSunterParameters.Default with { Version = "fs-measured-lower", NoMatchAtOrBelow = -7.07 };

    public enum Pair
    {
        NothingComparable, OnlyTheNameDiffers, OneStatedDifference, DifferenceBesideLowSupport, ProbableMatch, OneDocumentGuard, SourceQualityConcern,
        SuspectNationalIds, CalendarPattern, ScatteredBirthDates, ZeroInformationDifference, DeathBeforeAccountOpening, HardConflict, Match,
        LegalPersonAgainstOrganisation, PersonAgainstOrganisation,
    }

    // No discard arm: a row naming a pair this table lacks fails the build (CS8509).
#pragma warning disable CS8524
    private static (ScreenedSubject Subject, SourceProfile Profile, NewsItem[] News, FellegiSunterParameters? Set) Of(Pair pair) => pair switch
    {
        Pair.NothingComparable => (Customer(), Profile() with { Citizenship = [] }, [], null),
        Pair.OnlyTheNameDiffers => (Customer(), Profile("張文懷") with { Citizenship = [] }, [], null),
        Pair.OneStatedDifference => (Customer(), Profile(), Female, null),
        Pair.DifferenceBesideLowSupport => (Customer(), Profile("張文華", new PartialDate(1980)), Female, null),
        Pair.ProbableMatch => (Customer(), Profile("張文華", Born) with { Gender = Gender.Male }, [], null),
        Pair.OneDocumentGuard => (Customer(), Profile("張文懷"), [Item("張文懷（女，民國70年5月20日生）涉嫌詐欺。")], LowerThreshold),
        Pair.SourceQualityConcern => (Customer(), Profile() with { Findings = [$"{Findings.Unparseable}:Address"] }, Female, null),
        // Two valid national IDs on the Profile, one two positions from the customer's: a document conflict, not the gate's.
        Pair.SuspectNationalIds => (Customer() with { Document = NationalId },
            Profile() with { Documents = [NationalId with { Number = "A123456798" }, NationalId with { Number = "A124556788" }] }, Female, null),
        // Month and day agree, the year 11 apart: the ROC year read as 19xx.
        Pair.CalendarPattern => (Customer(), Profile("張文華", new PartialDate(1991, 5, 20)), Female, null),
        Pair.ScatteredBirthDates => (Customer(), Profile("張文華", new PartialDate(1979), new PartialDate(1980), new PartialDate(1981)), Female, null),
        // The default set does not weigh a differing nationality: its term is 0.
        Pair.ZeroInformationDifference => (Customer(), Profile() with { Citizenship = ["JP"] }, [], null),
        Pair.DeathBeforeAccountOpening => (Customer() with { AccountOpenedOn = new PartialDate(2021, 1, 1) }, Profile() with { DateOfDeath = new PartialDate(2020, 1, 1) }, Female, null),
        Pair.HardConflict => (Customer(), Profile() with { Gender = Gender.Female }, [], null),
        Pair.Match => (Customer() with { Document = Passport }, Profile() with { Documents = [Passport] }, [], null),
        Pair.LegalPersonAgainstOrganisation => (Customer() with { PartyType = "公司" }, Profile() with { RecordType = "Entity" }, Female, null),
        Pair.PersonAgainstOrganisation => (Customer(), Profile() with { RecordType = "Entity" }, Female, null),
    };
#pragma warning restore CS8524

    [Theory]
    [InlineData(Pair.NothingComparable, IdentityDecision.Review, false, false)]
    [InlineData(Pair.OnlyTheNameDiffers, IdentityDecision.Review, false, false)]
    [InlineData(Pair.OneStatedDifference, IdentityDecision.Review, true, false)]
    [InlineData(Pair.DifferenceBesideLowSupport, IdentityDecision.Review, false, false)]
    [InlineData(Pair.ProbableMatch, IdentityDecision.ProbableMatch, false, false)]
    [InlineData(Pair.OneDocumentGuard, IdentityDecision.Review, true, true)]
    [InlineData(Pair.SourceQualityConcern, IdentityDecision.Review, false, false)]
    [InlineData(Pair.SuspectNationalIds, IdentityDecision.Review, false, false)]
    [InlineData(Pair.CalendarPattern, IdentityDecision.Review, false, false)]
    [InlineData(Pair.ScatteredBirthDates, IdentityDecision.Review, false, false)]
    [InlineData(Pair.ZeroInformationDifference, IdentityDecision.Review, false, false)]
    // A death before account opening is a review note, not a source-quality concern.
    [InlineData(Pair.DeathBeforeAccountOpening, IdentityDecision.Review, true, false)]
    [InlineData(Pair.HardConflict, IdentityDecision.NoMatch, false, false)]
    [InlineData(Pair.Match, IdentityDecision.Match, false, false)]
    // Only a person against a Person record carries the note; any other pair takes the entity decision, REVIEW without identifiers.
    [InlineData(Pair.LegalPersonAgainstOrganisation, IdentityDecision.Review, false, false)]
    [InlineData(Pair.PersonAgainstOrganisation, IdentityDecision.Review, false, false)]
    public void Only_a_REVIEW_with_a_difference_and_no_support_carries_the_note(Pair pair, IdentityDecision decision, bool noted, bool oneDocument)
    {
        var (s, p, news, set) = Of(pair);

        var r = IdentityDecisionPolicy.Decide(s, p, news, rules: new(matchWeight: set));

        Assert.Equal((decision, noted, oneDocument),
            (r.Decision, r.ReasonCodes.Contains(ReasonCodes.EvidenceAgainstWithoutSupport), r.ReasonCodes.Contains(ReasonCodes.FsWeightNegativesOneDocument)));
        Assert.NotEqual(ReasonCodes.EvidenceAgainstWithoutSupport, r.ReasonCodes[0]);
    }
}
