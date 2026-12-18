namespace Aml.Core.PublicTextReading.NewsModels.Asking;

/// <summary>A word-piece id with its place in the text.</summary>
public readonly record struct TextToken(int Id, int Start, int End);

/// <summary><see cref="Width"/> int8 values per token, in token order.</summary>
public sealed record TokenVectors(IReadOnlyList<TextToken> Tokens, sbyte[] Values)
{
    public const int Width = 768;
}

/// <summary>The optional models of the paired-evidence reading (watchlist-and-adverse-information.md#paired-evidence-opt-in). A member
/// throws <see cref="InvalidDataException"/> when its input or answer does not have the expected shape.</summary>
public interface IEventEvidenceModels
{
    string Version { get; }

    int Classification { get; }

    int Separator { get; }

    int Unknown { get; }

    IReadOnlyList<TextToken> Tokens(string text);

    TokenVectors Vectors(string text);

    /// <summary>The first 25 labels of <see cref="EventLabels.All"/> as probabilities; null when the input does not fit.</summary>
    float[]? InEarlierContext(string form, string sentence, string earlier);

    /// <summary>26 logits in <see cref="EventLabels.All"/> order.</summary>
    float[] SubjectReader(int[] ids, int segment);

    /// <summary>26 logits in <see cref="EventLabels.All"/> order.</summary>
    float[] CastReader(int[] ids, int segment);

    /// <summary><paramref name="rows"/> holds occurrences × people rows of 2430 values.</summary>
    (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people);

    /// <summary><paramref name="rows"/> holds occurrences × people rows of 117 values.</summary>
    float[] EarlierParticipants(float[] rows, int occurrences, int people);

    /// <summary><paramref name="rows"/> holds <paramref name="count"/> rows of 122 values; one probability each.</summary>
    float[] Owner(float[] rows, int count);

    /// <summary>50 features to one score, compared with <see cref="AdditionBar"/>.</summary>
    float Addition(float[] features);

    float AdditionBar { get; }
}
