using Aml.Core.Cases;
using Aml.Core.Cases.Codes;

namespace Aml.Tests;

internal static class CodeCatalogAssert
{
    internal static void AssertKnown(CaseInput input, CaseAnalysis a)
    {
        var missing = EmittedCodes.Of(input, a).Where(c => CodeCatalog.Table.Entries(c).Count == 0).ToList();
        Assert.True(missing.Count == 0, "Not in CodeCatalog: " + string.Join(", ", missing));
    }
}
