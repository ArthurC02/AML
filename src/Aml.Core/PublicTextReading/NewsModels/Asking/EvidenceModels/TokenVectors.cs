namespace Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

/// <summary><see cref="Width"/> int8 values per token, in token order.</summary>
public sealed record TokenVectors(IReadOnlyList<TextToken> Tokens, sbyte[] Values)
{
    public const int Width = 768;
}
