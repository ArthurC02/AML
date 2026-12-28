using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventAnswers;

namespace Aml.Core.PublicTextReading.NewsModels.Corrections;

internal static class ListedEventRules
{
    internal static void DropFiledAppeal(ListedEvents events, bool release)
    {
        if (events.TryGet((NewsEventType.Appeal, NewsCertainty.Negated), out var dismissed) && events.TryGet((NewsEventType.Appeal, NewsCertainty.Stated), out var filed)
            && dismissed.P >= 0.95 && (release || dismissed.P >= filed.P)) events.Remove((NewsEventType.Appeal, NewsCertainty.Stated));
    }
}
