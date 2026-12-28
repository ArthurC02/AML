using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventAnswers;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Core.PublicTextReading.NewsModels.Corrections.CorrectionText;

namespace Aml.Core.PublicTextReading.NewsModels.AskingAgain;

internal sealed class EventOwnership(EventRoster roster, INewsModel model, int remaining)
{
    private readonly record struct StrongAnswer(Question Question, string Label, float Score);

    private string? Nearest(Question q, Func<string, bool> changesSubject)
    {
        var sentences = roster.Sentences;
        int index = sentences.IndexOf(q.Sentence);
        if (index < 0 || index != sentences.LastIndexOf(q.Sentence)) return null;
        var nearest = Enumerable.Range(0, sentences.Count).Where(i => sentences[i].Contains(q.Form, StringComparison.Ordinal))
            .OrderBy(i => Math.Abs(i - index)).FirstOrDefault(-1);
        if (nearest < 0 || SentenceText.OnlyAsRelation(sentences[nearest], [q.Form])) return null;
        var (from, to) = (Math.Min(nearest, index), Math.Max(nearest, index));
        if (sentences.Skip(from).Take(to - from + 1).Any(NamesOtherCase)) return null;
        return sentences.Skip(from + 1).Take(to - from - 1).Any(changesSubject) ? null : sentences[nearest];
    }

    private static bool HasForm(TaggedEntity owner, string sentence) =>
        owner.Forms.Append(owner.Name).Any(f => sentence.Contains(f, StringComparison.Ordinal));

    private static bool HoldsForm(TaggedEntity other, string form) =>
        other.Forms.Append(other.Name).Any(f => f.Contains(form, StringComparison.Ordinal));

    private bool Eligible(TaggedEntity owner, string form) =>
        form.Length > 1 && !roster.Entities.Any(e => !ReferenceEquals(owner, e) && HoldsForm(e, form));

    private bool Rival(TaggedEntity owner, string sentence) =>
        roster.Entities.Any(e => e.Role == "PER-Suspect" && !ReferenceEquals(owner, e) && HasForm(e, sentence));

    internal void Check(List<ListedEvents> listed)
    {
        var carried = roster.Questions.Where(q => !q.Whole && roster.IsSuspect(q.Entity) &&
            !HasForm(roster.Entities[q.Entity], q.Sentence)).Select(q => q.Sentence).ToHashSet();
        var questions = roster.Questions.Zip(roster.Answers).Where(x => !x.First.Whole || !carried.Contains(x.First.Sentence)).ToLookup(x => x.First.Entity);
        foreach (var i in roster.Suspects.TakeWhile(_ => remaining >= 3))
            Paired(roster.Entities[i], questions[i], listed[i]);
    }

    private void Paired(TaggedEntity owner, IEnumerable<(Question First, IReadOnlyDictionary<string, float> Second)> rows, ListedEvents listed)
    {
        var candidates = from row in rows
                         from score in row.Second
                         where Strong(score.Value) && score.Key is
                             "Investigation" or "Referral" or "Indictment" or "Questioning" or "Arrest" or "Detention" or "Bail"
                         where !Contrary(row.Second, score.Key)
                         orderby score.Value descending
                         select new StrongAnswer(row.First, score.Key, score.Value);
        foreach (var answer in candidates.TakeWhile(_ => remaining >= 3))
            TryPair(owner, answer, listed);
    }

    private void TryPair(TaggedEntity owner, StrongAnswer answer, ListedEvents listed)
    {
        var (q, label, score) = answer;
        var type = Enum.Parse<NewsEventType>(label);
        if (listed.Contains(type) || q.Sentence.Length > MaxQuote || HasForm(owner, q.Sentence) ||
            !Eligible(owner, q.Form) || Rival(owner, q.Sentence)) return;
        bool individual = type is not (NewsEventType.Investigation or NewsEventType.Referral);
        var named = Nearest(q, s => individual && Rival(owner, s));
        if (named is not null && Confirm(q, label, named)) listed.AddStated(type, score, q.Sentence);
    }

    private bool Confirm(Question q, string label, string named)
    {
        string[] windows = [named, named + "\n" + q.Sentence, q.Sentence + "\n" + named];
        if (!windows.All(w => model.EventInputFits!(q.Form, w))) return false;
        remaining -= windows.Length;
        var scores = model.Events(roster.Text, windows.Select(w => (q.Form, w)).ToList());
        return scores.Count == windows.Length && !Strong(scores[0].GetValueOrDefault(label)) &&
            Joined(scores[1], label) && Joined(scores[2], label);
    }

    private static bool Joined(IReadOnlyDictionary<string, float> answer, string label) =>
        Strong(answer.GetValueOrDefault(label)) && !Contrary(answer, label);
}
