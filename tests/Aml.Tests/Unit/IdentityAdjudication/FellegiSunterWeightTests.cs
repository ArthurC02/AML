using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>The Fellegi-Sunter match weight sums the weights of every group compared.</summary>
[Unit(typeof(FellegiSunter))]
public class FellegiSunterWeightTests
{
    private static SourceProfile Profile(string key, string[] names, IReadOnlyList<Document>? docs = null,
        IReadOnlyList<ProfileRelationship>? links = null, string recordType = "Person") =>
        new(ProfileKey.Of("DJ:" + key), Gender.Male, names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], links ?? [], null, [], [], docs, RecordType: recordType);

    private static ScreenedSubject Customer() => new(SubjectRole.Customer, null, ["Chang Wen-hua"], null, null, [], null, null, null, null, [], []);

    [Fact]
    public void A_score_sums_the_weights_of_every_group_compared()
    {
        var evidence = new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact),
            [EvidenceGroup.Gender] = new(EvidenceGroup.Gender, Direction.Prerequisite, ComparisonStatus.Conflict),
            [EvidenceGroup.Nationality] = new(EvidenceGroup.Nationality, Direction.Prerequisite, ComparisonStatus.Exact),
            [EvidenceGroup.DateOfBirth] = new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.Medium),
            [EvidenceGroup.Document] = new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict),
            [EvidenceGroup.Address] = new(EvidenceGroup.Address, Direction.Neutral, ComparisonStatus.Uncertain),
        };
        // The default set fs-synthetic-2-t1 holds the trained fs-synthetic-2 table: NATIONALITY:EXACT and DATE_OF_BIRTH:MONTH are not in it (0).
        var expected =
            Math.Log2(0.7840165721761884 / 0.2805881848580983)        // NAME:EXACT: 1.482
            + Math.Log2(0.004346926102256262 / 0.13647381178206344)   // GENDER:DIFFERENT: −4.972
            + Math.Log2(0.5174506828528073 / 0.9956803455723542);     // DOCUMENT:DIFFERENT: −0.944
        var score = FellegiSunter.Weigh(evidence, Customer(), Profile("1", ["Chang Wen-hua"]));
        Assert.Equal(5, score.Terms.Count);
        Assert.Equal(expected, score.Total, 9);
        Assert.Equal(-4.434, score.Total, 3);
    }
}
