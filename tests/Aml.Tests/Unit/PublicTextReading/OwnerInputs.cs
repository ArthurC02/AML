using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

internal static class OwnerInputs
{
    internal static int Label(string label) => EventLabels.All.ToList().IndexOf(label);

    internal static (TaggedEntity Person, EventAnswers.ListedEvents Listed) Suspect(string name, params (NewsEventType Type, double P)[] events) =>
        (ParticipantInputs.Suspect(name), new(events.ToDictionary(e => new EventStep(e.Type, NewsCertainty.Stated), e => new ListedEvent(e.P, ""))));

    internal static LoggedAnswer Asked(string name, string sentence, bool first, string label, float p)
    {
        var probabilities = new float[EventLabels.All.Count];
        probabilities[Label(label)] = p;
        return new(name, sentence, first, probabilities);
    }

    internal static List<EventSubject> Subjects(params (TaggedEntity Person, EventAnswers.ListedEvents Listed)[] people) =>
        EventSubject.Of(ParticipantInputs.Roster("", [.. people.Select(p => p.Person)]), [.. people.Select(p => p.Listed)], []);

    internal static SubjectOptions[] Options(EventRoster roster, (TaggedEntity Person, EventAnswers.ListedEvents Listed)[] people, LoggedAnswer[] answers) =>
        OwnerFeatures.Of(roster with { Entities = [.. people.Select(p => p.Person)], Profile = [.. people.Select(_ => false)] }, [.. people.Select(p => p.Listed)], answers);
}
