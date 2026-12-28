namespace Aml.Core.PartiesAndLists.Retrieval.Terms;

internal readonly record struct AverageLength(double Latin, double Cjk);

internal sealed class Bm25Scorer
{
    private const double K1 = 1.2;
    private const double B = 0.3;

    private readonly TermPostings _tokens;
    private readonly int _documents;
    private readonly AverageLength _average;

    public Bm25Scorer(TermPostings tokens, int documents, AverageLength average)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(documents);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(average.Latin);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(average.Cjk);
        (_tokens, _documents, _average) = (tokens, documents, average);
    }

    public Query For(IEnumerable<string> distinctQueryTokens)
    {
        var ids = _tokens.KnownIds(distinctQueryTokens);
        var idf = Array.ConvertAll(ids, id =>
        {
            var df = _tokens.DocumentFrequency(id);
            return Math.Log(1 + (_documents - df + 0.5) / (df + 0.5));
        });
        return new Query(this, ids, idf);
    }

    internal sealed class Query(Bm25Scorer scorer, int[] ids, double[] idf)
    {
        public IReadOnlyList<int> TokenIds => ids;

        public double Score(ReadOnlySpan<int> tokenIds, bool cjk)
        {
            var averageLength = cjk ? scorer._average.Cjk : scorer._average.Latin;
            var lengthNorm = 1 - B + B * tokenIds.Length / averageLength;
            var score = 0.0;
            for (var q = 0; q < ids.Length; q++) score += TermWeight(idf[q], tokenIds.Count(ids[q]), lengthNorm);
            return score;
        }

        private static double TermWeight(double idf, int tf, double lengthNorm) => tf == 0 ? 0 : idf * tf * (K1 + 1) / (tf + K1 * lengthNorm);
    }
}
