using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using TaggedEntity = Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

internal sealed record EventRoster(string Text, IReadOnlyList<TaggedEntity> Entities, IReadOnlyList<string> Sentences, IReadOnlyList<Question> Questions,
    IReadOnlyList<IReadOnlyDictionary<string, float>> Answers, bool Release, IReadOnlyList<bool> Profile, bool TableRows);
