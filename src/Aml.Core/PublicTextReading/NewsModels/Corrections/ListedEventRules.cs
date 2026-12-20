using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventAnswers;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

/// <summary>Rules that take a listed step away again.</summary>
internal static class ListedEventRules
{
    internal static void CheckSupport(ListedEvents events, (NewsEventType, NewsCertainty) key,
        IEnumerable<(Question Question, float Score)> rows, Func<Question, bool> excluded)
    {
        if (!events.TryGet(key, out var step)) return;
        var strong = rows.Where(r => Strong(r.Score)).ToList();
        if (strong.Any(r => Quote(r.Question.Sentence) == step.Quote) && strong.All(r => excluded(r.Question)) &&
            !Strong(1 - rows.Where(r => !Strong(r.Score)).Aggregate(1d, (none, r) => none * (1.0 - r.Score))))
            events.Remove(key);
    }

    /// <summary>An appeal filed and dismissed is one event.</summary>
    internal static void DropFiledAppeal(ListedEvents events, bool release)
    {
        if (events.TryGet((NewsEventType.Appeal, NewsCertainty.Negated), out var dismissed) && events.TryGet((NewsEventType.Appeal, NewsCertainty.Stated), out var filed)
            && dismissed.P >= 0.95 && (release || dismissed.P >= filed.P)) events.Remove((NewsEventType.Appeal, NewsCertainty.Stated));
    }
}
