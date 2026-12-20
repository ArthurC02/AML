using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The frame round a trigger and the clause asked again (watchlist-and-adverse-information.md#participants).</summary>
[Unit(typeof(EventFrames), typeof(FrameClause))]
public sealed class EventFramesTests
{
    private static readonly float One = FeatureScales.Count(1), Two = FeatureScales.Count(2);

    private static (float[][][] Frames, FakeNewsModel Model) Read(string text, TaggedEntity[] entities, int questions = 0)
    {
        var model = new FakeNewsModel(new Dictionary<string, string>(), ("張文華", "羈押", "Detention", .9f), ("李大明", "羈押", "Detention", .9f));
        List<Question> asked = [.. Enumerable.Repeat(new Question(0, "張文華", "（表）", false, false), questions)];
        var roster = Roster(text, entities, asked, [.. asked.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float>())]);
        return (EventFrames.Read(roster, Occurrences(roster), model, (_, _) => true)!, model);
    }

    [Theory]
    [InlineData("張文華另案在押，遭羈押。")]
    [InlineData("張文華在家中；遭羈押。")]
    public void The_frame_stops_at_a_stop_word_or_a_sentence_end_before_it(string text)
    {
        var (frames, model) = Read(text, [Suspect("張文華")]);

        Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0, 0, -1], frames[0][0]);
        Assert.Equal(0, model.Classifications);
    }

    [Fact]
    public void The_frame_takes_the_clause_before_and_the_clause_is_asked_again()
    {
        var (frames, model) = Read("張文華在家中，遭羈押。", [Suspect("張文華")]);

        // Detention, Detention-Negated, Detention-Requested share the trigger; one question answers all three.
        Assert.Equal([1, 1, 0, 1, 0, 0, One, .5f, 1, .9f], frames[0][0]);
        Assert.Equal(0f, frames[1][0][EventFrames.Again]);
        Assert.Equal(1, model.Classifications);
    }

    [Fact]
    public void At_a_sentences_start_the_frame_crosses_into_a_short_sentence_before_without_a_trigger()
    {
        var (frames, _) = Read("張文華在家中。遭羈押。", [Suspect("張文華")]);

        Assert.Equal([1, 1, 0, 1, 1, 0, One, .5f, 1, .9f], frames[0][0]);
    }

    [Theory]
    [InlineData("張文華遭逮捕。")]
    [InlineData("張文華在家中")]
    public void The_frame_does_not_cross_into_a_sentence_with_a_trigger_or_over_160_characters(string before)
    {
        var text = (before.EndsWith('。') ? before : before + new string('中', 155) + "。") + "遭羈押。";
        var (frames, _) = Read(text, [Suspect("張文華")]);
        var last = frames[^1][0];

        Assert.Equal([1, 0, 0, 0, 0, 0, 0, 0, 0, -1], last);
    }

    [Fact]
    public void Names_chained_by_a_list_mark_are_joint_and_the_last_is_marked()
    {
        var (frames, _) = Read("張文華、李大明遭羈押。", [Suspect("張文華"), Suspect("李大明")]);

        Assert.Equal([1, 1, 1, 0, 0, 0, Two, 0, 0, .9f], frames[0][0]);
        Assert.Equal([1, 1, 1, 0, 0, 0, Two, 0, 1, .9f], frames[0][1]);
    }

    [Fact]
    public void A_name_inside_a_longer_name_of_another_person_is_not_a_second_person()
    {
        var (frames, _) = Read("張文華遭羈押。", [Suspect("張文華"), Suspect("文華")]);

        Assert.Equal([1, 1, 0, 1, 0, 0, One, 0, 1, .9f], frames[0][0]);
        Assert.Equal([1, 0, 0, 0, 0, 0, One, 0, 0, -1], frames[0][1]);
    }

    [Theory]
    [InlineData(1199, 1)]
    [InlineData(1200, 0)]
    public void Re_reads_take_only_what_the_classification_limit_leaves_joint_frames_first_then_by_name(int questions, int asked)
    {
        var (frames, model) = Read("張文華與李大明在家中，遭羈押。", [Suspect("張文華"), Suspect("李大明")], questions);

        Assert.Equal(asked, model.Classifications);
        Assert.Equal((asked == 1 ? .9f : -1, -1f), (frames[0][0][EventFrames.Again], frames[0][1][EventFrames.Again]));
    }

    [Fact]
    public void At_most_12_clauses_are_asked_again()
    {
        var text = string.Concat(Enumerable.Range(1, 13).Select(i => $"張文華第{i}次在家中，遭羈押。"));

        var (_, model) = Read(text, [Suspect("張文華")]);

        Assert.Equal(EventFrames.MaxRereads, model.Classifications);
        Assert.Equal(12, EventFrames.MaxRereads);
    }
}
