using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

internal sealed partial class ContextProbe
{
    private sealed class LocalProbe(ContextProbe owner, INewsModel head, string text, List<string> rivals, HashSet<NewsEventType> seen)
    {
        private readonly Dictionary<NewsEventType, (float Score, string Quote)> proposed = [];

        internal void ProbeSentence(string form, string sentence)
        {
            foreach (Match part in Clause.Matches(sentence))
            {
                var clause = part.Value;
                if (clause.Length > EventQuestions.MaxQuote || rivals.Any(r => clause.Contains(r, StringComparison.Ordinal))) continue;
                foreach (var (type, removed) in Controls(clause, form))
                    if (!seen.Contains(type)) ProbeControl(form, clause, removed, type);
            }
        }

        private void ProbeControl(string form, string clause, string removed, NewsEventType type)
        {
            owner.Cued++;
            if (owner.remaining < 2) { owner.Exhausted++; return; }
            if (!owner.Fits(form, clause) || !owner.Fits(form, removed)) return;
            owner.Tested++;
            owner.remaining -= 2;
            var answers = head.Events(text, [(form, clause), (form, removed)]);
            var label = type.ToString();
            if (!answers[0].TryGetValue(label, out var original) || original < EventAnswers.EventThreshold) return;
            owner.Positive++;
            if (answers[1][label] >= EventAnswers.EventThreshold ||
                answers[0].Any(x => x.Key.StartsWith(label + "-", StringComparison.Ordinal) && x.Value >= EventAnswers.EventThreshold))
                return;
            if (original > proposed.GetValueOrDefault(type).Score) proposed[type] = (original, clause);
        }

        internal List<NewsModelEvent> Finish()
        {
            owner.Added += proposed.Count;
            return proposed.Select(x => new NewsModelEvent(x.Key, NewsCertainty.Stated,
                Math.Round((double)x.Value.Score, 2), x.Value.Quote)).ToList();
        }
    }
}
