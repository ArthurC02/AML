using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using static Aml.Tests.Unit.PublicTextReading.PairedEvidenceInputs;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PairedEvidenceReading), typeof(ParticipantReading))]
public sealed class PairedEvidenceModelInputsTests
{
    private const string Clause = "張文華昨日出庭，警方隨後逮捕";
    private static readonly float[] Current = [.45f], None = [0f], Earlier = [.5f];

    private readonly List<string> texts = [];
    private readonly List<(float[] Rows, int Occurrences, int People)> participants = [], earlier = [];
    private readonly List<(int[] Ids, int Segment)> subject = [];

    private FakeEventEvidence Recording()
    {
        var models = Models(AtBar);
        var logits = models.OnSubjectReader([], 0);
        models.OnVectors = t => Keep(texts, t, new TokenVectors(Characters(t), [.. Characters(t).SelectMany((_, i) => Enumerable.Repeat((sbyte)(i + 1), TokenVectors.Width))]));
        models.OnParticipants = (rows, n, p) => Keep(participants, (rows, n, p), (Current, None));
        models.OnEarlierParticipants = (rows, n, p) => Keep(earlier, (rows, n, p), Earlier);
        models.OnSubjectReader = (ids, segment) => Keep(subject, (ids, segment), logits);
        return models;
    }

    private static TAnswer Keep<TInput, TAnswer>(List<TInput> received, TInput input, TAnswer answer)
    {
        received.Add(input);
        return answer;
    }

    [Fact]
    public void From_a_tagged_text_each_model_receives_its_input_and_the_event_is_settled()
    {
        var model = Model(Recording(), Answered);

        var r = Read(Arrested, model);

        Assert.Equal(["Arrest"], Steps(r, "張文華"));
        Assert.Equal([("張文華", Arrested), ("張文華", Clause), ("張文華", Clause)], model.Asked);
        Assert.Equal([Arrested], texts);
        Assert.Equal([(1, 1, 117)], earlier.Select(e => (e.Occurrences, e.People, e.Rows.Length)));
        Assert.Equal([(1, 1, 2430)], participants.Select(e => (e.Occurrences, e.People, e.Rows.Length)));
        AssertRow(participants[0].Rows, earlier[0].Rows);
        int[] ids = [101, .. Ids("甲某"), 102, 1, .. Ids("甲某"), 2, .. Ids("昨日出庭，警方隨後"), 8, .. Ids("逮捕。"), 102];
        var (received, segment) = Assert.Single(subject);
        Assert.Equal(4, segment);
        Assert.Equal(ids, received);
    }

    private static int[] Ids(string text) => [.. text.Select(c => 100000 + c)];

    private static void AssertRow(float[] row, float[] features)
    {
        Assert.Equal(.3f, features[0]);
        Assert.Equal(features, row[..117]);
        Assert.Equal((13f, 1f, 7f), (row[117..885].Distinct().Single(), row[885..1653].Distinct().Single(), row[1653..2421].Distinct().Single()));
        Assert.Equal([1, 1, 0, 1, 0, 0, .2f, .5f, 1], row[2421..]);
    }
}
