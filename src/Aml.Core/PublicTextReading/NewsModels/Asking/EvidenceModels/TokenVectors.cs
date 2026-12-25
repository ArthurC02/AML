namespace Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

public sealed record TokenVectors(IReadOnlyList<TextToken> Tokens, sbyte[] Values)
{
    public const int Width = 768;
}
