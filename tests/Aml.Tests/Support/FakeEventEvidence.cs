using System.Collections.Concurrent;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Tests;

/// <summary>Stands in for the paired-evidence models: each member answers through a settable delegate and counts its calls.</summary>
internal sealed class FakeEventEvidence : IEventEvidenceModels
{
    public string Version { get; set; } = "evidence:test";
    public int Classification { get; set; } = 101;
    public int Separator { get; set; } = 102;
    public int Unknown { get; set; } = 100;
    public float AdditionBar { get; set; } = 0.5f;

    public Func<string, IReadOnlyList<TextToken>> OnTokens { get; set; } = _ => [];
    public Func<string, TokenVectors> OnVectors { get; set; } = _ => new([], []);
    public Func<string, string, string, float[]?> OnInEarlierContext { get; set; } = (_, _, _) => new float[25];
    public Func<int[], int, float[]> OnSubjectReader { get; set; } = (_, _) => new float[26];
    public Func<int[], int, float[]> OnCastReader { get; set; } = (_, _) => new float[26];
    public Func<float[], int, int, (float[], float[])> OnParticipants { get; set; } = (_, o, p) => (new float[o * p], new float[o]);
    public Func<float[], int, int, float[]> OnEarlierParticipants { get; set; } = (_, o, p) => new float[o * p];
    public Func<float[], int, float[]> OnOwner { get; set; } = (_, n) => new float[n];
    public Func<float[], float> OnAddition { get; set; } = _ => 0f;

    // Counted safely when a test drives the members from several threads.
    private readonly ConcurrentDictionary<string, int> calls = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, int> Calls => calls;

    public IReadOnlyList<TextToken> Tokens(string text) => Count(nameof(Tokens), OnTokens(text));
    public TokenVectors Vectors(string text) => Count(nameof(Vectors), OnVectors(text));
    public float[]? InEarlierContext(string form, string sentence, string earlier) => Count(nameof(InEarlierContext), OnInEarlierContext(form, sentence, earlier));
    public float[] SubjectReader(int[] ids, int segment) => Count(nameof(SubjectReader), OnSubjectReader(ids, segment));
    public float[] CastReader(int[] ids, int segment) => Count(nameof(CastReader), OnCastReader(ids, segment));
    public (float[] Person, float[] None) Participants(float[] rows, int occurrences, int people) => Count(nameof(Participants), OnParticipants(rows, occurrences, people));
    public float[] EarlierParticipants(float[] rows, int occurrences, int people) => Count(nameof(EarlierParticipants), OnEarlierParticipants(rows, occurrences, people));
    public float[] Owner(float[] rows, int count) => Count(nameof(Owner), OnOwner(rows, count));
    public float Addition(float[] features) => Count(nameof(Addition), OnAddition(features));

    public int CallsTo(string member) => calls.TryGetValue(member, out var n) ? n : 0;

    private T Count<T>(string member, T answer)
    {
        calls.AddOrUpdate(member, 1, (_, n) => n + 1);
        return answer;
    }
}
