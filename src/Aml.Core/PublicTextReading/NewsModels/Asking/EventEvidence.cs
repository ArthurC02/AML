using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;


namespace Aml.Core.PublicTextReading.NewsModels.Asking;

internal static class EventEvidence
{
    private static readonly IReadOnlyDictionary<string, float> Missing = new Dictionary<string, float>();

    /// <summary>
    /// The model's answers as given. A model that checks its inputs is asked each distinct pair once.
    /// An answer count other than the questions' leaves every question unanswered: answers are never paired by position.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyDictionary<string, float>> Read(INewsModel model, string text, List<Question> asked)
    {
        var pairs = asked.Select(q => (q.Form, q.Sentence)).ToList();
        var unique = model.EventInputFits is null ? pairs : pairs.Distinct().ToList();
        IReadOnlyList<IReadOnlyDictionary<string, float>> scores = unique.Count == 0 ? [] : model.Events(text, unique);
        if (scores.Count != unique.Count) return [.. pairs.Select(_ => Missing)];
        return unique.Count == pairs.Count ? scores : Repeated(pairs, unique, scores);
    }

    private static IReadOnlyList<IReadOnlyDictionary<string, float>> Repeated(List<(string, string)> pairs,
        List<(string, string)> unique, IReadOnlyList<IReadOnlyDictionary<string, float>> scores)
    {
        var byPair = unique.Zip(scores).ToDictionary(x => x.First, x => x.Second);
        return [.. pairs.Select(p => byPair[p])];
    }
}
