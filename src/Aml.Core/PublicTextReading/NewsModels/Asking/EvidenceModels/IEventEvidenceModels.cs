namespace Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

public interface IEventEvidenceModels
{
    string Version { get; }

    int Classification { get; }

    int Separator { get; }

    int Unknown { get; }

    IReadOnlyList<TextToken> Tokens(string text);

    TokenVectors Vectors(string text);

    float[]? InEarlierContext(string form, string sentence, string earlier);

    float[] SubjectReader(int[] ids, int segment);

    float[] CastReader(int[] ids, int segment);

    (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people);

    float[] EarlierParticipants(float[] rows, int occurrences, int people);

    float[] Owner(float[] rows, int count);

    float Addition(float[] features);

    float AdditionBar { get; }
}
