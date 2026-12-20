using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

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

    /// <summary>The labels of <see cref="EventLabels.All"/> but its last, as probabilities; null when the input does not fit.</summary>
    float[]? InEarlierContext(string form, string sentence, string earlier);

    /// <summary>A logit a label, in <see cref="EventLabels.All"/> order.</summary>
    float[] SubjectReader(int[] ids, int segment);

    /// <summary>A logit a label, in <see cref="EventLabels.All"/> order.</summary>
    float[] CastReader(int[] ids, int segment);

    /// <summary><paramref name="rows"/> holds occurrences × people rows of the current participant features.</summary>
    (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people);

    /// <summary><paramref name="rows"/> holds occurrences × people rows of the occurrence features.</summary>
    float[] EarlierParticipants(float[] rows, int occurrences, int people);

    /// <summary><paramref name="rows"/> holds <paramref name="count"/> rows of owner features; one probability each.</summary>
    float[] Owner(float[] rows, int count);

    /// <summary>The addition features to one score, compared with <see cref="AdditionBar"/>.</summary>
    float Addition(float[] features);

    float AdditionBar { get; }
}
