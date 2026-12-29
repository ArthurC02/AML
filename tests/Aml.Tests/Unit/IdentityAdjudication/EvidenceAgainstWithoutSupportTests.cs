using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(WeighedPair), typeof(IdentityDecisionPolicy), Rule = "identity-rules.md#evidence-against-without-support")]
public class EvidenceAgainstWithoutSupportTests
{
    private const string Woman = "張文華（女）涉嫌詐欺。";
    private static readonly PartialDate Year = new(1980);
    private static readonly ScreenedSubject Subject = Customer();
    private static readonly SourceProfile Person = Listed() with { Gender = null };
    private static readonly SourceProfile Stateless = Person with { Citizenship = [] };
    private static readonly SourceProfile OtherName = Person with { Names = ["張文懷"] };
    private static readonly SourceProfile SuspectIds = Person with { Identifications = [NationalId with { Number = "A123456798" }, NationalId with { Number = "A124556788" }] };

    private static NewsItem Item(string text) => News(text, new(2026, 11, 20)) with { ItemId = null };

    private static SourceProfile Births(params PartialDate[] births) => Person with { DatesOfBirth = births };

    public static TheoryData<string, ScreenedSubject, SourceProfile, string?, IdentityDecision, bool> Pairs() => new()
    {
        { "nothing comparable", Subject, Stateless, null, Review, false },
        { "only the name differs", Subject, Stateless with { Names = ["張文懷"] }, null, Review, false },
        { "one stated difference", Subject, Person, Woman, Review, true },
        { "a difference beside LOW support", Subject, Births(Year), Woman, Review, false },
        { "PROBABLE_MATCH", Subject, Births(Born) with { Gender = Gender.Male }, null, ProbableMatch, false },
        { "source-quality concern", Subject, Person with { Findings = [Finding.Of(Findings.Unparseable, "Address")] }, Woman, Review, false },
        { "suspect national IDs", Subject with { Identification = NationalId }, SuspectIds, Woman, Review, false },
        { "calendar pattern", Subject, Births(new PartialDate(1991, 5, 20)), Woman, Review, false },
        { "scattered birth dates", Subject, Births(new(1979), Year, new(1981)), Woman, Review, false },
        { "a difference that tells nothing", Subject, Person with { Citizenship = ["JP"] }, null, Review, false },
        { "death before account opening", Subject with { AccountOpenedOn = new(2021, 1, 1) }, Person with { DateOfDeath = new(2020, 1, 1) }, Woman, Review, true },
        { "hard conflict", Subject, Person with { Gender = Gender.Female }, null, NoMatch, false },
        { "MATCH", Subject with { Identification = Passport }, Person with { Identifications = [Passport] }, null, Match, false },
        { "legal person against an organisation", Subject with { PartyType = "公司" }, Person with { RecordType = "Entity" }, Woman, Review, false },
        { "person against an organisation", Subject, Person with { RecordType = "Entity" }, Woman, Review, false },
    };

    private static (bool Noted, bool OneDocument) Notes(IdentityResult r)
    {
        Assert.NotEqual(ReasonCodes.EvidenceAgainstWithoutSupport, r.ReasonCodes[0]);
        return (r.ReasonCodes.Contains(ReasonCodes.EvidenceAgainstWithoutSupport), r.ReasonCodes.Contains(ReasonCodes.FsWeightNegativesOneDocument));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Only_a_REVIEW_with_a_difference_and_no_support_carries_the_note(string pair, ScreenedSubject s, SourceProfile p, string? news, IdentityDecision decision, bool noted)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, news is null ? null : Item(news));
        Assert.Equal((pair, decision, (noted, false)), (pair, r.Decision, Notes(r)));
    }

    [Fact]
    public void Differences_that_all_come_from_one_document_keep_the_pair_at_REVIEW()
    {
        var set = FellegiSunterParameters.Default with { Version = "fs-measured-lower", NoMatchAtOrBelow = -7.07 };
        var r = IdentityDecisionPolicy.Decide(Subject, OtherName, [Item("張文懷（女，民國70年5月20日生）涉嫌詐欺。張文懷（民國60年5月20日生）否認。")], rules: IdentityRules.Weighing(set));
        Assert.Equal((Review, (true, true)), (r.Decision, Notes(r)));
    }

    [Fact]
    public void A_near_birth_date_adds_nothing_to_a_gender_difference_from_another_document()
    {
        var set = FellegiSunterParameters.Default with { Version = "fs-measured-lower", NoMatchAtOrBelow = -7.07 };
        var r = IdentityDecisionPolicy.Decide(Subject, OtherName, [Item("張文懷（女）涉嫌詐欺。"), Item("張文懷（民國70年5月20日生）遭起訴。")], rules: IdentityRules.Weighing(set));
        Assert.Equal((Review, -4.65), (r.Decision, Math.Round(r.MatchWeight!.Total, 3)));
    }
}
