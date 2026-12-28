using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(OccurrenceRow), typeof(OccurrenceSentence), typeof(OccurrenceAnchor), typeof(WordPath), typeof(WordClasses))]
public sealed class OccurrenceRowTests
{
    private const string Sentence = "李大明曾遭羈押後，張文華與律師陳美玲於本案均曾遭約談並聲請羈押，另案被害人搜查線影業曾遭扣押。";
    private const string Text = "陳美玲到庭。張文華未到庭。" + Sentence + "王小明離席。李大明離席。";
    private const int FirstDetention = 5, SecondDetention = 29, CompanyName = 37;
    private const int Wenhua = 0, Daming = 1, Meiling = 2, Company = 3;
    private const float One = .2f, Two = .317f, Three = .4f, Four = .4644f, Five = .517f;

    private sealed record Blocks(float[] Answer, float[] Sentence, float[] Cue, string Label, float[] Place, float[] Rival, float[] Words, float[] Nearest);

    private static readonly TaggedEntity[] Entities =
    [
        Suspect("張文華"), new("李大明", ["李大明"], "PER-Victim", 2), new("陳美玲", ["陳美玲"], "PER-Suspect", 3),
        new("搜查線影業", ["搜查線影業"], "ORG-Other", 1), new("王小明", ["王小明"], "PER-Other", 1),
    ];

    private static readonly List<EventOccurrence> Read = Occurrences(Roster(Text, Entities,
        [new(Wenhua, "張文華", Sentence, false, false), new(Daming, "李大明", Sentence, true, false), new(Meiling, "陳美玲", Sentence, false, true)],
        [
            new Dictionary<string, float> { ["Detention"] = .6f, ["Detention-Requested"] = .1f },
            new Dictionary<string, float> { ["Detention"] = .3f, ["Detention-Requested"] = .2f },
            new Dictionary<string, float> { ["Detention"] = .8f, ["Detention-Requested"] = .35f, ["prior"] = .3f },
        ]) with
    { Release = true });

    private static void AssertRow(Blocks expected, int anchor, int person)
    {
        var occurrence = Read.Single(o => o.SentenceIndex == 2 && o.Label == Label(expected.Label) && o.Anchor == anchor);
        float[] row = [.. occurrence.People[person].Features.Select(v => MathF.Round(v, 4))];

        Assert.Equal(117, row.Length);
        Assert.Equal(expected.Answer, row[..2]);
        Assert.Equal(expected.Sentence, row[2..24]);
        Assert.Equal(expected.Cue, row[24..34]);
        Assert.Equal([.. Enumerable.Range(0, 25).Select(h => h == Label(expected.Label) ? 1f : 0f)], row[34..59]);
        Assert.Equal(expected.Place, row[59..71]);
        Assert.Equal(expected.Rival, row[71..83]);
        Assert.Equal(expected.Words, row[83..111]);
        Assert.Equal(expected.Nearest, row[111..]);
    }

    [Fact]
    public void A_person_named_in_the_triggers_clause_before_it() =>
        AssertRow(new(
            Answer: [.8f, .154f],
            Sentence: [1, 1, 0, 1, 1, 0, 0, 0, Three, One, Five, Four, 1, 0, 1, .5f, 0, .3191f, Five, Five, One, .3f],
            Cue: [Two, 0, 1, 1, .3636f, 1, 0, 1, .617f, 0],
            Label: "Detention",
            Place: [1, 1, 0, 1, 1, One, 0, Two, 1, 0, Five, 1],
            Rival: [1, 0, One, 0, .6f, 0, 1, 1, 1, 1, 0, 1],
            Words: [2, 8, 3, 20, 7, 22, 19, 2, 16, 10, 1, 14, 15, 20, 7, 12, 19, 13, 10, 7, 5, 20, 7, 8, 6, 0, 0, 0],
            Nearest: [1, .6316f, 1, 0, 0, 0]), SecondDetention, Meiling);

    [Fact]
    public void A_person_named_in_an_earlier_clause_with_others_and_a_nearer_trigger_between() =>
        AssertRow(new(
            Answer: [.2f, -.154f],
            Sentence: [1, 1, 1, 0, 0, 1, 0, 0, Two, One, Five, Four, 1, 0, 0, 0, .5f, 0, Five, Five, 0, 0],
            Cue: [Two, 0, 1, 0, .2162f, .5f, 1, 1, .617f, 1],
            Label: "Detention-Requested",
            Place: [1, 1, 0, 1, 1, One, 0, Two, 1, 0, Five, 1],
            Rival: [0, 1, 0, Two, .35f, 0, 1, 1, 0, 0, 0, 0],
            Words: [2, 8, 1, 20, 7, 22, 19, 2, 16, 10, 2, 14, 15, 20, 7, 12, 19, 13, 10, 7, 5, 20, 7, 8, 6, 0, 0, 0],
            Nearest: [.3333f, .4528f, 0, 0, 0, 0]), SecondDetention, Daming);

    [Fact]
    public void A_company_not_asked_about_whose_name_begins_with_the_trigger() =>
        AssertRow(new(
            Answer: [0, -1],
            Sentence: [0, 1, 0, 0, 0, 0, 0, 1, One, One, Five, Four, 1, 0, 0, 0, 0, .7872f, Five, Five, 0, 0],
            Cue: [One, 1, 1, 1, 1, 1, 0, 0, .7872f, 0],
            Label: "Search",
            Place: [1, 1, 1, 0, 0, 0, 0, One, 1, 0, Three, 0],
            Rival: [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0],
            Words: [7, 22, 19, 2, 16, 10, 2, 14, 15, 20, 7, 12, 7, 19, 13, 10, 1, 20, 7, 8, 6, 0, 0, 0, 0, 0, 0, 0],
            Nearest: [1, 1, 1, 1, 1, 1]), CompanyName, Company);

    [Fact]
    public void A_person_named_in_the_clause_after_the_triggers() =>
        AssertRow(new(
            Answer: [.6f, .0451f],
            Sentence: [1, 1, 0, 0, 1, 0, 0, 0, One, One, Five, Four, 1, 0, 1, 1, 0, .1915f, Five, Five, One, 0],
            Cue: [Two, 0, 0, 0, .6667f, .5f, 0, 1, .1064f, 0],
            Label: "Detention",
            Place: [1, 1, 0, 0, 0, 0, One, One, 0, 0, Two, 0],
            Rival: [0, 0, 0, One, .3f, 1, 0, 0, 0, 0, 0, 0],
            Words: [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 8, 3, 20, 22, 19, 1, 16, 10, 2, 14, 15, 20, 7, 12, 7],
            Nearest: [.5f, .6316f, 0, 1, .8571f, 1]), FirstDetention, Wenhua);
}
