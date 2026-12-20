using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Answers pooled over repeated sentences (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(RepeatedSentences))]
public sealed class RepeatedSentencesTests
{
    private static List<IReadOnlyDictionary<string, float>> Answers(params float[] arrest) =>
        [.. arrest.Select(p => (IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["Arrest"] = p })];

    private static float[] Arrest(List<IReadOnlyDictionary<string, float>> pooled) => [.. pooled.Select(a => a.GetValueOrDefault("Arrest"))];

    [Fact]
    public void Repeats_keep_the_strongest_and_only_two_sentences_a_label()
    {
        List<Question> asked =
        [
            new(0, "張文華", "甲", false, false), new(0, "張文華", " 甲 ", false, false), new(0, "張文華", "乙", false, false),
            new(0, "張文華", "丙", false, false), new(1, "李大明", "甲", false, false), new(0, "張文華", "甲", true, true),
        ];

        var pooled = RepeatedSentences.Pool(asked, Answers(.20f, .25f, .19f, .18f, .8f, .9f));

        Assert.Equal([0f, .25f, .19f, 0f, .8f, .9f], Arrest(pooled));
    }

    [Fact]
    public void Sentences_differing_only_in_white_space_are_one()
    {
        List<Question> asked = [new(0, "張文華", "張文華遭逮捕。", false, false), new(0, "張文華", "張文華 遭逮捕。\n", false, false)];

        Assert.Equal([0f, .6f], Arrest(RepeatedSentences.Pool(asked, Answers(.5f, .6f))));
    }

    [Fact]
    public void An_equal_repeat_keeps_the_first()
    {
        List<Question> asked = [new(0, "張文華", "甲", false, false), new(0, "張文華", "甲", false, false)];

        Assert.Equal([.5f, 0f], Arrest(RepeatedSentences.Pool(asked, Answers(.5f, .5f))));
    }

    [Fact]
    public void The_third_strongest_distinct_sentence_is_dropped()
    {
        List<Question> asked = [new(0, "張文華", "甲", false, false), new(0, "張文華", "乙", false, false), new(0, "張文華", "丙", false, false)];

        Assert.Equal([.3f, 0f, .7f], Arrest(RepeatedSentences.Pool(asked, Answers(.3f, .1f, .7f))));
    }

    [Fact]
    public void Whole_and_case_only_questions_are_pooled_apart()
    {
        List<Question> asked =
        [
            new(0, "張文華", "甲", false, false), new(0, "張文華", "甲", true, false), new(0, "張文華", "甲", true, true),
            new(0, "張文華", "乙", true, false), new(0, "張文華", "丙", true, false),
        ];

        Assert.Equal([.1f, .2f, .3f, .4f, 0f], Arrest(RepeatedSentences.Pool(asked, Answers(.1f, .2f, .3f, .4f, .15f))));
    }

    [Fact]
    public void Each_label_is_pooled_on_its_own()
    {
        List<Question> asked = [new(0, "張文華", "甲", false, false), new(0, "張文華", "甲", false, false)];
        List<IReadOnlyDictionary<string, float>> answers =
        [
            new Dictionary<string, float> { ["Arrest"] = .9f, ["Detention"] = .1f },
            new Dictionary<string, float> { ["Arrest"] = .2f, ["Detention"] = .6f },
        ];

        var pooled = RepeatedSentences.Pool(asked, answers);

        Assert.Equal(new Dictionary<string, float> { ["Arrest"] = .9f }, pooled[0]);
        Assert.Equal(new Dictionary<string, float> { ["Detention"] = .6f }, pooled[1]);
    }
}
