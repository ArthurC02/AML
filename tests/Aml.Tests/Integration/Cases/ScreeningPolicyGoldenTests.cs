using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Integration.Cases;

/// <summary>Screening policy on Golden Cases: the legal stage read from GC-12's news, and every disposition of GC-01 advisory.</summary>
[Integration(typeof(SourceConditions), typeof(DispositionPolicy))]
public class ScreeningPolicyGoldenTests
{
    // legal stage.

    [Fact]
    public void gc_12_stays_indicted()
    {
        var a = CaseAnalyzer.Analyze(TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-12")), TestDates.AsOf);
        Assert.Equal(LegalStage.Indicted, Assert.Single(a.Hits).Conditions.Single(c => c.Type == ListType.AdverseMedia).LegalStage);
    }

    // every disposition in the analysis JSON is advisory.

    [Fact]
    public void every_disposition_in_the_analysis_json_is_advisory()
    {
        var input = TxtCaseReader.Read(GoldenCaseFiles.Folder("GC-01"));
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        foreach (var json in new[] { JsonSerializer.Serialize(analysis, AmlJson.Options), JsonSerializer.Serialize(ExplanationBuilder.Build(input, analysis), AmlJson.Options) })
        {
            var dispositions = JsonDocument.Parse(json).RootElement.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("disposition")).ToList();
            Assert.NotEmpty(dispositions);
            Assert.All(dispositions, d => Assert.True(d.GetProperty("advisory").GetBoolean()));
        }
    }
}
