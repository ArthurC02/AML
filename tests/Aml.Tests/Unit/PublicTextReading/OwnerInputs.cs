using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Made-up entities and logged answers for the owner tests.</summary>
internal static class OwnerInputs
{
    internal static int Label(string label) => EventLabels.All.ToList().IndexOf(label);

    internal static OwnerEntity Suspect(string name, params (NewsEventType Type, double P)[] events) =>
        new(name, [], false, NewsParty.Suspect, false, 1, [.. events.Select(e => new NewsModelEvent(e.Type, NewsCertainty.Stated, e.P, ""))]);

    internal static LoggedAnswer Asked(string name, string sentence, bool first, string label, float p)
    {
        var probabilities = new float[EventLabels.All.Count];
        probabilities[Label(label)] = p;
        return new(name, sentence, first, probabilities);
    }

    internal static List<EventSubject> Subjects(params OwnerEntity[] entities) => EventSubject.Of(entities, false, []);
}
