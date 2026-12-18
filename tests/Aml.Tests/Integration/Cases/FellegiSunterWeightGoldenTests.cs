using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

/// <summary>The Fellegi-Sunter match weight of the trained default set, term by term, on a Golden Case.</summary>
[Integration(typeof(CaseAnalyzer), typeof(TxtCaseReader))]
public class FellegiSunterWeightGoldenTests
{
    private static SourceProfile Profile(string key, string[] names, IReadOnlyList<Document>? docs = null,
        IReadOnlyList<ProfileRelationship>? links = null, string recordType = "Person") =>
        new(ProfileKey.Of("DJ:" + key), Gender.Male, names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], links ?? [], null, [], [], docs, RecordType: recordType);

    [Fact]
    public void Fellegi_sunter_weights_follow_the_trained_default_set_and_weigh_prerequisites()
    {
        var gc11 = CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-11")), TestDates.AsOf).Hits[0].Identity;
        var weight = gc11.MatchWeight!;
        // name, gender and nationality EXACT, a year-precision DOB: nothing else weighs
        Assert.Equal(["NAME:EXACT", "GENDER:EXACT", "NATIONALITY:EXACT", "DATE_OF_BIRTH:YEAR"], weight.Terms.Select(t => t.Level));
        Assert.Equal("fs-synthetic-2-t1", weight.ParameterVersion);
        // The trained set has no NATIONALITY:EXACT: listed unweighted.
        var nationality = Assert.Single(weight.Terms, t => t.Level == "NATIONALITY:EXACT");
        Assert.Equal((null, 0.0), (nationality.M, nationality.Weight));
        // fs-synthetic-2 DOB YEAR m 0.41332212649716327, u 0.02150308707685757 times two Profile DOBs: 3.265
        Assert.Equal(Math.Log2(0.41332212649716327 / (0.02150308707685757 * 2)), Assert.Single(weight.Terms, t => t.Level == "DATE_OF_BIRTH:YEAR").Weight, 9);

        var conflict = FellegiSunter.Weigh(new Dictionary<EvidenceGroup, Evidence>
        {
            [EvidenceGroup.Document] = new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict),
        }, Customer(), Profile("1", ["Chang Wen-hua"]));
        Assert.True(conflict.Total < 0);
    }

    private static ScreenedSubject Customer() => new(SubjectRole.Customer, null, ["Chang Wen-hua"], null, null, [], null, null, null, null, [], []);

}
