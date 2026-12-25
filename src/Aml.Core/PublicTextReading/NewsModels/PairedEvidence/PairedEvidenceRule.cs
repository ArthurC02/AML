namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal static class PairedEvidenceRule
{
    internal const float Bar = 0.40f;

    internal static bool Lists(bool settled, bool paired, Func<float> subjectScore, Func<float> castScore) =>
        settled || (paired && (subjectScore() >= Bar || castScore() >= Bar));
}
