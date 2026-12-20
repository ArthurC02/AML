using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The addition model's 50 features of one subject and label (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(AdditionFeatures))]
public sealed class AdditionFeaturesTests
{
    // The name in the first clause, the arrest's trigger in the second: one Arrest occurrence, the person outside its clause.
    private const string Text = "張文華昨日出庭，警方隨後逮捕。";

    private static (EventRoster Roster, ParticipantReading Reading) Read(float arrest)
    {
        var roster = Roster(Text, [Suspect("張文華")], [new Question(0, "張文華", Text, false, false)], [Answer("Arrest", arrest)]);
        var models = new FakeEventEvidence
        {
            OnVectors = t => new(Characters(t), new sbyte[Characters(t).Count * TokenVectors.Width]),
            OnParticipants = (_, n, p) => ([.. Enumerable.Repeat(.45f, n * p)], new float[n]),
            OnEarlierParticipants = (_, n, p) => [.. Enumerable.Repeat(.5f, n * p)],
        };
        return (roster, ParticipantReading.Read(roster, new FakeNewsModel(new Dictionary<string, string>()), models, (_, _) => true)!);
    }

    private static EventSubject Subject(double original) => OwnerInputs.Subjects(OwnerInputs.Suspect("張文華", (NewsEventType.Arrest, original)))[0];

    [Fact]
    public void One_subjects_features_in_their_places()
    {
        var (roster, reading) = Read(.6f);
        var context = new Dictionary<(string Form, string Sentence), float[]> { [("張文華", Text)] = new float[25] };
        context[("張文華", Text)][Label("Arrest")] = .7f;

        var x = AdditionFeatures.Of(Label("Arrest"), [0], Subject(.5), new(roster, reading, context), new(Core: true, Found: false, Verifier: .3f), auto: true)!;

        var one = FeatureScales.Count(1);
        Assert.Equal(50, x.Length);
        // found, core, the reading's probability, the owner score, the highest answer, named, unnamed, context, their minimum,
        // answers at .4, context answers at .4, participant evidence, anchored occurrences, earlier, current, agreement, lost.
        Assert.Equal([0, 1, .5f, .3f, .6f, .6f, 0, .7f, .6f, one, one, one, one, .5f, .45f, .45f, 0], x[..17]);
        // Asked again (nothing re-read here) and in the trigger's clause.
        Assert.Equal((0f, 0f), (x[18], x[20]));
        // People, no Profile names, not a release, a suspect, one label read, not a certainty, not prior, a context answer.
        Assert.Equal([one, 1, 0, 1, one, 0, 0, 1], x[21..29]);
        // No other person; no clause read again at or above 0.
        Assert.Equal((0f, 0f), (x[47], x[48]));
    }

    [Fact]
    public void Nothing_speaking_for_the_label_gives_no_features()
    {
        var (roster, reading) = Read(0f);

        Assert.Null(AdditionFeatures.Of(Label("Indictment"), [0], Subject(0), new(roster, reading, new Dictionary<(string, string), float[]>()), new(Core: false, Found: false, Verifier: 0), auto: true));
    }
}
