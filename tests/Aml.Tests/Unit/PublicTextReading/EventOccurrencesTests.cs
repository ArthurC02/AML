using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Core.PublicTextReading.NewsModels.Participants.Words;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Occurrences and the 117 features of a person at one (watchlist-and-adverse-information.md#participants).</summary>
[Unit(typeof(EventOccurrences), typeof(OccurrenceSentence), typeof(OccurrenceAnchor), typeof(OccurrenceRow), typeof(WordPath), typeof(WordClasses))]
public sealed class EventOccurrencesTests
{
    private static EventRoster Asked(string sentence, float first, float second) =>
        Roster(sentence, [Suspect("張文華"), Suspect("李大明")],
            [new Question(0, "張文華", sentence, false, false), new Question(1, "李大明", sentence, false, false)],
            [Answer("Detention", first), Answer("Detention", second)]);

    private static List<EventOccurrence> Read(string sentence, float first, float second) => Occurrences(Asked(sentence, first, second));

    // Three occurrences (the Detention labels) of two persons are six rows.
    [Theory]
    [InlineData(6, 3)]
    [InlineData(5, null)]
    public void Rows_past_the_bound_give_no_occurrences(int maxRows, int? count)
    {
        var roster = Asked("張文華與李大明共同遭羈押。", .8f, .3f);

        Assert.Equal(count, EventOccurrences.Of(roster, Positions(roster), maxRows)?.Count);
    }

    [Fact]
    public void One_trigger_gives_an_occurrence_to_each_label_of_its_kind_with_a_row_of_117_a_person()
    {
        // 張0 文1 華2 與3 李4 大5 明6 共7 同8 遭9 羈10 押11 。12
        var occurrences = Read("張文華與李大明共同遭羈押。", .8f, .3f);

        Assert.Equal([Label("Detention"), Label("Detention-Negated"), Label("Detention-Requested")], occurrences.Select(o => o.Label));
        Assert.All(occurrences, o => Assert.Equal((0, 10, 12), (o.SentenceIndex, o.Anchor, o.End)));
        Assert.All(occurrences.SelectMany(o => o.People), r => Assert.Equal(117, r.Features.Length));
    }

    [Fact]
    public void The_chosen_features_of_a_person_named_in_the_triggers_clause_with_joint_words()
    {
        var row = Read("張文華與李大明共同遭羈押。", .8f, .3f)[0].People[0].Features;

        Assert.Equal(.8f, row[0]);
        Assert.Equal(1f, row[3]);
        Assert.Equal(0f, row[15]);
        Assert.Equal(1f, row[63]);
        Assert.Equal(1f, row[71]);
        Assert.Equal([.. Enumerable.Range(0, 25).Select(h => h == Label("Detention") ? 1f : 0f)], row[34..59]);
    }

    [Fact]
    public void A_sentence_naming_a_group_without_joint_words()
    {
        var row = Read("張文華、李大明等2人遭羈押。", .8f, .3f)[0].People[1].Features;

        Assert.Equal((.3f, 1f, 1f, 0f), (row[0], row[3], row[15], row[63]));
    }

    [Fact]
    public void Without_a_trigger_a_label_answered_gives_one_occurrence_for_the_sentence()
    {
        var occurrences = Read("張文華與李大明到庭。", .001f, 0f);

        Assert.Equal((Label("Detention"), -1, -1), (occurrences.Single().Label, occurrences[0].Anchor, occurrences[0].End));
        Assert.Equal(0f, occurrences[0].People[0].Features[71]);
    }

    [Fact]
    public void Answers_not_one_a_question_give_no_occurrences()
    {
        var roster = Roster("張文華遭羈押。", [Suspect("張文華")], [new Question(0, "張文華", "張文華遭羈押。", false, false)], []);

        Assert.Null(EventOccurrences.Of(roster, Positions(roster)));
    }
}
