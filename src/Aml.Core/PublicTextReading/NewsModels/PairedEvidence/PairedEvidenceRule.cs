namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

/// <summary>A label is listed when it is settled, or when a participant pair holds it and either cross-sentence reader reads it at
/// .40 (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
internal static class PairedEvidenceRule
{
    internal const float Bar = 0.40f;

    /// <summary>A reader is asked only when its answer can change the outcome: the subject reader for a paired label not settled, the
    /// cast reader only when the subject reader stays below the bar.</summary>
    internal static bool Lists(bool settled, bool paired, Func<float> subjectScore, Func<float> castScore) =>
        settled || (paired && (subjectScore() >= Bar || castScore() >= Bar));
}
