using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Tests.Unit.PublicTextReading;

internal static class ParticipantInputs
{
    internal static TaggedEntity Suspect(string name) => new(name, [name], "PER-Suspect", 1);

    internal static List<TextToken> Characters(string text)
    {
        var counts = TextSpacing.NonWhiteSpaceBefore(text);
        return [.. Enumerable.Range(0, text.Length).Where(i => counts[i + 1] > counts[i]).Select(i => new TextToken(0, i, i + 1))];
    }

    internal static EventRoster Roster(string text, TaggedEntity[] entities, List<Question>? questions = null, List<IReadOnlyDictionary<string, float>>? answers = null) =>
        new(new(text), entities, Sentences(text), questions ?? [], answers ?? [], false, [.. entities.Select(_ => false)], false, []);

    internal static PairedModels Models(FakeEventEvidence evidence) =>
        new(new FakeNewsModel(new Dictionary<string, string>()) { EventInputFits = (_, _) => true, EventEvidence = evidence }, EvidenceBounds.Default);

    internal static SentencePositions Positions(EventRoster roster) => SentencePositions.Of(roster.Text, roster.Sentences, Characters(roster.Text))!;

    internal static List<EventOccurrence> Occurrences(EventRoster roster) => EventOccurrences.Of(roster, Positions(roster))!;

    internal static IReadOnlyDictionary<string, float> Answer(string label, float p) => new Dictionary<string, float> { [label] = p };

    internal static int Label(string label) => EventLabels.All.ToList().IndexOf(label);
}
