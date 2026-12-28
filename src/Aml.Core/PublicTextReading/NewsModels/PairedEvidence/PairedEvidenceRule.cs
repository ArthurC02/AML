namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal static class PairedEvidenceRule
{
    internal const float Bar = 0.40f;

    internal static bool Lists(bool settled, bool paired, IEnumerable<float> readerScores) => settled || (paired && readerScores.Any(p => p >= Bar));
}
