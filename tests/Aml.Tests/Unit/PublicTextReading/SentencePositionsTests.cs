using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(SentencePositions))]
public sealed class SentencePositionsTests
{
    private const string Text = "張文華 遭起訴。\n李大明 獲釋。";

    [Fact]
    public void White_space_is_not_counted_in_a_sentences_places()
    {
        var positions = SentencePositions.Of(Text, ["張文華 遭起訴。", "李大明 獲釋。"], ParticipantInputs.Characters(Text))!;

        Assert.Equal([0, 3, 3, 7, 10, 10, 13], new[] { (0, 0), (0, 3), (0, 4), (0, 8), (1, 3), (1, 4), (1, 7) }.Select(p => positions.Position(p.Item1, p.Item2)));
    }

    [Fact]
    public void Sentences_that_do_not_hold_the_text_give_no_positions() =>
        Assert.Null(SentencePositions.Of(Text, ["張文華 遭起訴。"], ParticipantInputs.Characters(Text)));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(6, 3)]
    [InlineData(12, 3)]
    public void A_place_falls_in_the_token_starting_at_it_or_the_last_before_it_counted_from_vector_1(int place, int vector)
    {
        var positions = SentencePositions.Of(Text, ["張文華 遭起訴。", "李大明 獲釋。"], [new TextToken(9, 0, 3), new TextToken(9, 4, 7), new TextToken(9, 7, 8)])!;

        Assert.Equal(vector, positions.Token(place));
    }

    [Fact]
    public void An_occurrence_reads_the_trigger_centre_the_nearest_mention_and_their_midpoint()
    {
        var positions = SentencePositions.Of(Text, ["張文華 遭起訴。", "李大明 獲釋。"], ParticipantInputs.Characters(Text))!;

        static OccurrenceAnchor At(int anchor, int end) => new(0, anchor, end, [], "", []);

        Assert.Equal((5, 1, 3), positions.Vectors(0, At(5, 7), [0, 10]));
        Assert.Equal((4, 0, 0), positions.Vectors(0, At(-1, -1), []));
        Assert.Equal((0, 0, 0), positions.Vectors(-1, At(5, 7), [0]));
    }
}
