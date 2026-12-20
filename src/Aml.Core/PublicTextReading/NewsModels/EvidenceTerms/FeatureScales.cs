namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

/// <summary>The two scales every feature is written in: a count as log2(1 + n) / 5 capped at 1, and a flag as 1 or 0.</summary>
internal static class FeatureScales
{
    internal static float Count(int n) => Math.Min(1f, MathF.Log2(1 + n) / 5);

    internal static float Flag(bool yes) => yes ? 1 : 0;
}
