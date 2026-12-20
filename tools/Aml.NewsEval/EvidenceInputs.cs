using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

// Forward every request. The counters observe actual product calls without reusing a previous answer.
internal sealed class EvidenceInputs(INewsModel reader) : INewsModel, IEventEvidenceModels
{
    private readonly IEventEvidenceModels evidence = reader.EventEvidence ?? throw new InvalidOperationException();
    private int tags, pairs, vectors, earlier, participants, previous, owners, additions, subjects, casts;

    public string Version => reader.Version;
    public Func<string, string, bool>? EventInputFits => reader.EventInputFits;
    public IEventEvidenceModels EventEvidence => this;
    string IEventEvidenceModels.Version => evidence.Version;
    public int Classification => evidence.Classification;
    public int Separator => evidence.Separator;
    public int Unknown => evidence.Unknown;
    public float AdditionBar => evidence.AdditionBar;
    public IReadOnlyList<TextToken> Tokens(string text) => evidence.Tokens(text);

    public IReadOnlyList<TaggedSpan> Tag(string text)
    {
        tags++;
        return reader.Tag(text);
    }

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> requests)
    {
        pairs += requests.Count;
        return reader.Events(text, requests);
    }

    public TokenVectors Vectors(string text)
    {
        vectors++;
        return evidence.Vectors(text);
    }

    public float[]? InEarlierContext(string form, string sentence, string context)
    {
        var result = evidence.InEarlierContext(form, sentence, context);
        if (result is not null) earlier++;
        return result;
    }

    public (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people)
    {
        participants += occurrences;
        return evidence.Participants(rows, occurrences, people);
    }

    public float[] EarlierParticipants(float[] rows, int occurrences, int people)
    {
        previous += occurrences;
        return evidence.EarlierParticipants(rows, occurrences, people);
    }

    public float[] Owner(float[] rows, int count)
    {
        owners += count;
        return evidence.Owner(rows, count);
    }

    public float Addition(float[] features)
    {
        additions++;
        return evidence.Addition(features);
    }

    public float[] SubjectReader(int[] ids, int segment)
    {
        subjects++;
        return evidence.SubjectReader(ids, segment);
    }

    public float[] CastReader(int[] ids, int segment)
    {
        casts++;
        return evidence.CastReader(ids, segment);
    }

    public void Report() =>
        Console.WriteLine($"tags={tags} eventPairs={pairs} vectors={vectors} context={earlier} participants={participants} earlierParticipants={previous} owners={owners} additions={additions} subject={subjects} cast={casts}");
}
