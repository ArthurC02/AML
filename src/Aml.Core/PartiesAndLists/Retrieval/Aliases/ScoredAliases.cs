namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

internal readonly ref struct ScoredAliases(ReadOnlySpan<int> aliases, ReadOnlySpan<double> scores, double floor)
{
    private readonly double _floor = floor;

    public ReadOnlySpan<int> Aliases { get; } = aliases;

    public ReadOnlySpan<double> Scores { get; } = scores;

    public bool Counts(int i) => Scores[i] > 0 && Scores[i] >= _floor;
}
