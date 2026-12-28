using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalyzer), typeof(TxtCaseReader))]
public class FellegiSunterWeightGoldenTests
{
    [Fact]
    public void Fellegi_sunter_weights_follow_the_trained_default_set_and_weigh_prerequisites()
    {
        var weight = CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-11")), TestDates.AsOf).Alerts[0].Identity.MatchWeight!;
        Assert.Equal(["NAME:EXACT", "GENDER:EXACT", "NATIONALITY:EXACT", "DATE_OF_BIRTH:YEAR"], weight.Terms.Select(t => t.Level));
        Assert.Equal("fs-synthetic-2-t1", weight.ParameterVersion);
        var nationality = Assert.Single(weight.Terms, t => t.Level == "NATIONALITY:EXACT");
        Assert.Equal((null, 0.0), (nationality.M, nationality.Weight));
        Assert.Equal(Math.Log2(0.41332212649716327 / (0.02150308707685757 * 2)), Assert.Single(weight.Terms, t => t.Level == "DATE_OF_BIRTH:YEAR").Weight, 9);
    }
}
