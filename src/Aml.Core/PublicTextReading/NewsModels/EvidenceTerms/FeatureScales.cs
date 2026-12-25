namespace Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

internal static class FeatureScales
{
    internal static float Count(int n) => Math.Min(1f, MathF.Log2(1 + n) / 5);

    internal static float Flag(bool yes) => yes ? 1 : 0;
}
