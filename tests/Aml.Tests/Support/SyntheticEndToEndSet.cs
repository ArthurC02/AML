using Aml.Tests.Synthetic;

namespace Aml.Tests;

/// <summary>The synthetic end-to-end set generated and run once per test process.</summary>
internal static class SyntheticEndToEndSet
{
    internal static readonly Lazy<(IReadOnlyList<SyntheticCase> Cases, IReadOnlyList<PairOutcome> Outcomes)> Set = new(() =>
    {
        var cases = SyntheticCaseGenerator.Generate();
        return (cases, SyntheticMeasure.Run(cases, SyntheticAssumptions.Default.AsOf));
    });
}
