namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

internal readonly ref struct ScoredAliases(ReadOnlySpan<int> aliases, ReadOnlySpan<double> scores, double floor)
{
    public ReadOnlySpan<int> Aliases { get; } = aliases;

    public ReadOnlySpan<double> Scores { get; } = scores;

    public double Floor { get; } = floor;
}
