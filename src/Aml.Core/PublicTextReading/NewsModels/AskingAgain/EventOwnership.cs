using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventAnswers;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Core.PublicTextReading.NewsModels.Corrections.CorrectionText;

namespace Aml.Core.PublicTextReading.NewsModels.AskingAgain;

/// <summary>A step written without the suspect's name, confirmed by asking the model again with the nearest naming sentence.</summary>
internal sealed class EventOwnership(string text, INewsModel model, Func<string, string, bool> fits, int remaining)
{
    private static string? Nearest(List<string> sentences, string form, string action, Func<string, bool> changesSubject)
    {
        int index = sentences.IndexOf(action);
        if (index < 0 || index != sentences.LastIndexOf(action)) return null;
        var nearest = Enumerable.Range(0, sentences.Count).Where(i => sentences[i].Contains(form, StringComparison.Ordinal))
            .OrderBy(i => Math.Abs(i - index)).FirstOrDefault(-1);
        if (nearest < 0 || SentenceText.OnlyAsRelation(sentences[nearest], [form])) return null;
        var (from, to) = (Math.Min(nearest, index), Math.Max(nearest, index));
        if (sentences.Skip(from).Take(to - from + 1).Any(NamesOtherCase)) return null;
        return sentences.Skip(from + 1).Take(to - from - 1).Any(changesSubject) ? null : sentences[nearest];
    }

    private static bool HasForm(TaggedEntity owner, string sentence) =>
        owner.Forms.Append(owner.Name).Any(f => sentence.Contains(f, StringComparison.Ordinal));

    private static bool HoldsForm(TaggedEntity other, string form) =>
        other.Forms.Append(other.Name).Any(f => f.Contains(form, StringComparison.Ordinal));

    private static bool Eligible(TaggedEntity owner, List<TaggedEntity> entities, string form) =>
        form.Length > 1 && !entities.Any(e => !ReferenceEquals(owner, e) && HoldsForm(e, form));

    private static bool Rival(TaggedEntity owner, List<TaggedEntity> entities, string sentence) =>
        entities.Any(e => e.Role == "PER-Suspect" && !ReferenceEquals(owner, e) && HasForm(e, sentence));

    /// <summary>Spends only the classifications left after every question, three a confirmation.</summary>
    internal void Check(List<string> sentences, List<TaggedEntity> entities, List<Question> asked,
        IReadOnlyList<IReadOnlyDictionary<string, float>> answers, List<ListedEvents> listed)
    {
        var suspects = Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect").ToList();
        var carried = asked.Where(q => !q.Whole && entities[q.Entity].Role == "PER-Suspect" &&
            !HasForm(entities[q.Entity], q.Sentence)).Select(q => q.Sentence).ToHashSet();
        var questions = asked.Zip(answers).Where(x => !x.First.Whole || !carried.Contains(x.First.Sentence)).ToLookup(x => x.First.Entity);
        foreach (var i in suspects.TakeWhile(_ => remaining >= 3))
            Paired(sentences, entities, entities[i], questions[i], listed[i]);
    }

    private void Paired(List<string> sentences, List<TaggedEntity> entities, TaggedEntity owner,
        IEnumerable<(Question First, IReadOnlyDictionary<string, float> Second)> rows, ListedEvents listed)
    {
        var candidates = from row in rows
                         from score in row.Second
                         where Strong(score.Value) && score.Key is
                             "Investigation" or "Referral" or "Indictment" or "Questioning" or "Arrest" or "Detention" or "Bail"
                         where !Contrary(row.Second, score.Key)
                         orderby score.Value descending
                         select (row.First, score.Key, score.Value);
        foreach (var (q, label, score) in candidates.TakeWhile(_ => remaining >= 3))
            TryPair(sentences, entities, owner, q, label, score, listed);
    }

    // A sentence naming a rival suspect never links. Investigation and referral are whole-case steps
    // (EventAnswers.WholeCaseSteps), so a rival named between the two sentences does not block them.
    private void TryPair(List<string> sentences, List<TaggedEntity> entities, TaggedEntity owner, Question q, string label, float score, ListedEvents listed)
    {
        var type = Enum.Parse<NewsEventType>(label);
        if (listed.Contains(type) || q.Sentence.Length > MaxQuote || HasForm(owner, q.Sentence) ||
            !Eligible(owner, entities, q.Form) || Rival(owner, entities, q.Sentence)) return;
        bool individual = type is not (NewsEventType.Investigation or NewsEventType.Referral);
        var named = Nearest(sentences, q.Form, q.Sentence, s => individual && Rival(owner, entities, s));
        if (named is not null && Confirm(q, label, named)) listed.AddStated(type, score, q.Sentence);
    }

    private bool Confirm(Question q, string label, string named)
    {
        string[] windows = [named, named + "\n" + q.Sentence, q.Sentence + "\n" + named];
        if (!windows.All(w => fits(q.Form, w))) return false;
        remaining -= windows.Length;
        var scores = model.Events(text, windows.Select(w => (q.Form, w)).ToList());
        return scores.Count == windows.Length && !Strong(scores[0].GetValueOrDefault(label)) &&
            Joined(scores[1], label) && Joined(scores[2], label);
    }

    private static bool Joined(IReadOnlyDictionary<string, float> answer, string label) =>
        Strong(answer.GetValueOrDefault(label)) && !Contrary(answer, label);
}
