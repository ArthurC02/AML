using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal sealed record EventRoster(DocumentText Document, IReadOnlyList<TaggedEntity> Entities, List<string> Sentences, IReadOnlyList<Question> Questions,
    IReadOnlyList<IReadOnlyDictionary<string, float>> Answers, bool Release, IReadOnlyList<bool> Profile, bool ProfileMode, IReadOnlyList<string> Tagged)
{
    internal string Text => Document.Text;

    internal bool TableRows => Document.DefendantRows is { Count: > 0 };

    internal bool Judgment => CourtOrder.Heading(Sentences) >= 0;

    internal List<int> Suspects => [.. Enumerable.Range(0, Entities.Count).Where(i => Entities[i].IsSuspect)];

    internal IEnumerable<(Question Question, IReadOnlyDictionary<string, float> Answer)> Answered => Questions.Zip(Answers);

    internal IEnumerable<IGrouping<int, (Question Question, IReadOnlyDictionary<string, float> Answer)>> AnsweredBySuspect =>
        Answered.Where(row => Entities[row.Question.Entity].IsSuspect).GroupBy(row => row.Question.Entity);
}
