using System.Text.Json;

namespace Aml.MatchEval;

internal sealed record SecondPolicy(double? MaxE, double? DisagreementFloor);
internal sealed record SecondCuts(SecondPolicy D, SecondPolicy B);
internal readonly record struct SecondFactor(double DScale, double BScale, double Disagreement)
{
    internal double Weight(string name) => name == "D" ? -Math.Log2(DScale) : Math.Log2(BScale);
}

internal readonly record struct SecondEvidence(double E, double EquivalentB, double Disagreement, double PosteriorD, double PosteriorB)
{
    internal bool Matches(string name, double? threshold) => (name == "D" ? E : EquivalentB) < threshold;
    internal bool Rejects(double? floor) => Disagreement < floor;
    internal string Decide(string name, SecondPolicy policy)
    {
        var match = Matches(name, policy.MaxE);
        var reject = Rejects(policy.DisagreementFloor);
        return match == reject ? "REVIEW" : match ? "MATCH" : "NO_MATCH";
    }
}

internal sealed class SecondFormula(JsonElement cfg, double prior)
{
    private readonly LayerFormula stated = new(cfg);
    private readonly double population = cfg.GetProperty("formula").GetProperty("population").GetDouble();
    internal readonly string[] Fields = cfg.GetProperty("formula").GetProperty("fieldOrder").Deserialize<string[]>()!;

    internal SecondEvidence Read(LayerObservation row)
    {
        Span<SecondFactor> factors = stackalloc SecondFactor[Fields.Length];
        ReadFields(row, factors);
        return Combine(factors);
    }

    internal void ReadFields(LayerObservation row, Span<SecondFactor> factors)
    {
        for (int f = 0; f < factors.Length; f++)
        {
            var (m, u, conflict) = stated.StatedField(f, row);
            factors[f] = new(conflict ? 1 / m : u, m / u, conflict ? m : 1);
        }
    }

    internal SecondEvidence Combine(ReadOnlySpan<SecondFactor> factors, int omit = -1)
    {
        double e = population, ratio = 1, disagreement = 1;
        for (int i = 0; i < factors.Length; i++)
        {
            if (i == omit) continue;
            e *= factors[i].DScale;
            ratio *= factors[i].BScale;
            disagreement *= factors[i].Disagreement;
        }
        return new(e, population / ratio, disagreement, prior / (prior + (1 - prior) * e / population),
            prior * ratio / (prior * ratio + (1 - prior)));
    }
}
