using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Integration.IdentityAdjudication;

/// <summary>
/// The match weight's default parameter set (identity-adjudication.md#calibration-weight) is the trained fs-synthetic-2 as
/// the tool's file holds it, with only its version and its MATCH threshold set.
/// </summary>
[Integration(typeof(FellegiSunterParameters))]
public class MatchWeightFileTests
{
    // The default set is the trained fs-synthetic-2 with the upper threshold: the tool's file's content with only its
    // version and matchAtOrAbove changed (line endings follow the checkout).
    [Fact]
    public void The_embedded_default_is_the_trained_set_with_its_thresholds()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        static string Lf(string text) => text.ReplaceLineEndings("\n");
        var tool = Lf(File.ReadAllText(Path.Combine(root.FullName, "tools", "Aml.MatchEval", "fs-synthetic-2.json")));
        var embedded = Lf(File.ReadAllText(Path.Combine(root.FullName, "src", "Aml.Core", "IdentityAdjudication", "Data", "fs-synthetic-2-t1.json")));
        var withThresholds = tool
            .Replace("\"version\": \"fs-synthetic-2\",", "\"version\": \"fs-synthetic-2-t1\",", StringComparison.Ordinal)
            .Replace("\"matchAtOrAbove\": null,", "\"matchAtOrAbove\": 23.61,", StringComparison.Ordinal);
        Assert.NotEqual(tool, withThresholds);
        Assert.Equal(withThresholds, embedded);
        Assert.Equal(embedded, Lf(EmbeddedTables.Text("fs-synthetic-2-t1.json")));
        // Either line ending reads as the same set.
        Assert.Equal(FellegiSunterParameters.FromJson(embedded).ToJson(), FellegiSunterParameters.FromJson(embedded.Replace("\n", "\r\n", StringComparison.Ordinal)).ToJson());

        var d = FellegiSunterParameters.Default;
        Assert.Equal(("fs-synthetic-2-t1", (double?)null, (double?)23.61, 12), (d.Version, d.NoMatchAtOrBelow, d.MatchAtOrAbove, d.Levels.Count));
        // NAME:EXACT as trained: m 0.7840165721761884, u 0.2805881848580983.
        Assert.Equal(new FellegiSunterLevel(0.7840165721761884, 0.2805881848580983), d.Levels["NAME:EXACT"]);
        // The policy fields the file leaves out take their defaults.
        Assert.Equal((true, 2, -1.0, Strength.Medium, Strength.High, true, 1 - 1e-6, 1, true),
            (d.NameFrequencyAsU, d.MinimumNegativeGroups, d.InformativeNegativeWeight, d.NoMatchBlockingSupport, d.MatchSupportStrength,
             d.SeveralDatesFactor, d.SeveralDatesUBound, d.NearNameEditDistance, d.FarNameTakesNearWeight));
        // No prerequisite and no STATED_* group: what news states is supplementary.
        Assert.Equal("DATE_OF_BIRTH,DOCUMENT,OTHER_IDENTIFIER,EMPLOYMENT,RELATIONSHIP,COMPANY_ASSOCIATION,ADDRESS,TEMPORAL_ROLE,ENTITY_IDENTIFIER",
            string.Join(",", d.DiscriminatingGroups.Select(EnumCodes.Code)));
        Assert.Equal("GENDER>STATED_GENDER;DATE_OF_BIRTH>STATED_BIRTH_DATE>STATED_AGE", string.Join(";", d.Facts.Select(f => string.Join(">", f.Select(EnumCodes.Code)))));
    }

    // What the concluding pair shows: the explanation, the evidence score, the catalog, the lineage and the Case status.
}
