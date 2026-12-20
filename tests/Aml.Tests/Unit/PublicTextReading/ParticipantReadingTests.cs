using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The participant models' rows and the evidence they give (watchlist-and-adverse-information.md#participants).</summary>
[Unit(typeof(ParticipantReading), typeof(ParticipantEvidence))]
public sealed class ParticipantReadingTests
{
    // 張0 文1 華2 與3 李4 大5 明6 共7 同8 遭9 羈10 押11 。12: both in the trigger's clause; three occurrences (Detention and its two certainties).
    private const string Text = "張文華與李大明共同遭羈押。";

    private static FakeEventEvidence Models(string text, float[] current, float[] earlier, List<(float[] Rows, int Occurrences)>? seen = null) => new()
    {
        // Token t's 768 values are all t + 1, so a vector index reads back as its own value.
        OnVectors = t => new(Characters(t), [.. Characters(t).SelectMany((_, i) => Enumerable.Repeat((sbyte)(i + 1), TokenVectors.Width))]),
        OnParticipants = (rows, n, p) =>
        {
            seen?.Add((rows, n));
            return ([.. Enumerable.Range(0, n * p).Select(x => current[x % p])], new float[n]);
        },
        OnEarlierParticipants = (_, n, p) => [.. Enumerable.Range(0, n * p).Select(x => earlier[x % p])],
    };

    private static ParticipantReading? Read(string text, TaggedEntity[] entities, FakeEventEvidence models) =>
        ParticipantReading.Read(Roster(text, entities), new FakeNewsModel(new Dictionary<string, string>()), models, (_, _) => true);

    [Theory]
    [InlineData(.40f, .40f, true)]
    [InlineData(.39999998f, .40f, false)]
    [InlineData(.40f, .39999998f, false)]
    public void Evidence_is_paired_only_when_both_models_reach_40(float earlier, float current, bool paired)
    {
        Assert.Equal(.39999998f, MathF.BitDecrement(.40f));

        Assert.Equal(paired, new ParticipantEvidence(0, "Detention", 0, 10, true, false, false, 0, earlier, current).Paired);
    }

    [Fact]
    public void A_rival_in_the_triggers_clause_with_a_higher_smaller_score_takes_the_evidence()
    {
        var reading = Read(Text, [Suspect("張文華"), Suspect("李大明")], Models(Text, [.5f, .9f], [.45f, .8f]))!;
        var detention = reading.Evidence.Where(e => e.Site.Label == "Detention").ToList();

        // 張文華: min(.45, .5) = .45 below 李大明's min(.8, .9) = .8; 李大明: .45 is not above .8.
        Assert.Equal([(0, true), (1, false)], detention.Select(e => (e.Site.Who, e.Site.Lost)));
        Assert.Equal((.45f, .5f, true, true), (detention[0].Site.Earlier, detention[0].Site.Current, detention[0].Site.Same, detention[0].Site.Shared));
    }

    [Fact]
    public void Below_40_from_both_models_is_no_evidence() =>
        Assert.Empty(Read(Text, [Suspect("張文華"), Suspect("李大明")], Models(Text, [MathF.BitDecrement(.40f), .1f], [.39f, .2f]))!.Evidence);

    [Fact]
    public void The_current_models_row_is_the_features_the_three_vectors_and_nine_frame_values()
    {
        var seen = new List<(float[] Rows, int Occurrences)>();
        Read(Text, [Suspect("張文華"), Suspect("李大明")], Models(Text, [0f, 0f], [0f, 0f], seen));
        var (rows, n) = seen.Single();
        var first = rows[..2430];

        Assert.Equal((3, 3 * 2 * 2430), (n, rows.Length));
        // The trigger's centre 羈 is place 10, vector 11; the mention 張文華 at 0, vector 1; half-way place 5, vector 6.
        Assert.All(first[117..885], v => Assert.Equal(11f, v));
        Assert.All(first[885..1653], v => Assert.Equal(1f, v));
        Assert.All(first[1653..2421], v => Assert.Equal(6f, v));
        Assert.Equal([1, 1, 1, 0, 0, 0, FeatureScales.Count(2), 0, 0], first[2421..]);
    }

    [Fact]
    public void Occurrences_go_to_the_models_128_at_a_time()
    {
        var text = string.Concat(Enumerable.Range(0, 43).Select(i => $"張文華第{i}次遭羈押。"));
        var seen = new List<(float[] Rows, int Occurrences)>();

        Read(text, [Suspect("張文華")], Models(text, [0f], [0f], seen));

        Assert.Equal([128, 1], seen.Select(s => s.Occurrences));
    }

    [Fact]
    public void A_score_outside_its_range_leaves_no_reading()
    {
        var models = Models(Text, [.5f, .9f], [.45f, .8f]);
        models.OnParticipants = (_, n, p) => ([.. Enumerable.Repeat(.6f, n * p)], [.. Enumerable.Repeat(.5f, n)]);

        Assert.Null(Read(Text, [Suspect("張文華"), Suspect("李大明")], models));
    }
}
