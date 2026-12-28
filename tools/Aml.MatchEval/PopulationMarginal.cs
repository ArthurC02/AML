namespace Aml.MatchEval;

internal static partial class PopulationWorld
{
    private sealed class Marginal
    {
        private readonly string[] names;
        private readonly double[] end;
        private readonly Dictionary<string, int> positions;

        internal Marginal(Dictionary<string, double> weights, int population)
        {
            names = weights.Keys.Order(StringComparer.Ordinal).ToArray();
            positions = new(names.Length, StringComparer.Ordinal);
            end = new double[names.Length];
            double sum = 0;
            for (int i = 0; i < names.Length; i++)
            {
                positions.Add(names[i], i);
                sum += weights[names[i]];
                Largest = Math.Max(Largest, weights[names[i]] / population);
                end[i] = sum / population;
            }
            if (Math.Abs(end[^1] - 1) > .0000001) throw new InvalidDataException("Population mass mismatch.");
            end[^1] = 1;
        }

        internal double Largest { get; private set; }

        internal string Draw(double u)
        {
            int pos = Array.BinarySearch(end, u);
            return names[Math.Min(pos < 0 ? ~pos : pos + 1, names.Length - 1)];
        }

        internal (double Start, double End) Interval(string name)
        {
            if (!positions.TryGetValue(name, out int pos)) return default;
            return (pos == 0 ? 0 : end[pos - 1], end[pos]);
        }
    }
}
