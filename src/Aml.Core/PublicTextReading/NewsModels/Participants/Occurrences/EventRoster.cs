using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using TaggedEntity = Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

/// <summary>What the reading already holds, given to the paired evidence as it is: the entities, the sentences, the questions
/// asked and their answers (one a question), whether the text is a court's release, which entities are the Profile's, and
/// whether the text had parsed table rows.</summary>
internal sealed record EventRoster(string Text, IReadOnlyList<TaggedEntity> Entities, IReadOnlyList<string> Sentences, IReadOnlyList<Question> Questions,
    IReadOnlyList<IReadOnlyDictionary<string, float>> Answers, bool Release, IReadOnlyList<bool> Profile, bool TableRows);
