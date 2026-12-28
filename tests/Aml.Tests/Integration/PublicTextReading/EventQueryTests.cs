using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(EventQuery), typeof(MentionContexts), typeof(QueryAnchors))]
public sealed class EventQueryTests
{
    [Theory]
    [InlineData("法院\n被告甲甲\n主 文\n甲甲與乙乙", "甲甲", 3)]
    [InlineData("法院\n被告甲甲\n主 文\n甲甲與乙乙", "乙乙", 4)]
    [InlineData("文內提及判決主文內容。", "甲甲", 5)]
    [InlineData("法院\n主文\n內容", "", 5)]
    [InlineData("主文", "甲甲", 5)]
    [InlineData("😀法院\n被告Ａ０１\n主\r\n文\n內容", "A01", 3)]
    public void Caption_observations_append_literal_presence_absence_or_unknown_after_the_unchanged_query(string text, string mention, long marker)
    {
        long[] ids = [2, 4, 3, 1, 4, 2, 5, 3], types = [0, 0, 0, 1, 1, 1, 1, 1];
        var (actual, segments) = EventQuery.CaptionObservation(new(ids, types), EventQuery.EventCaption(text), mention);
        Assert.Equal([.. ids, marker], actual);
        Assert.Equal([.. types, 1L], segments);
        Assert.Equal(new long[] { 2, 4, 3, 1, 4, 2, 5, 3 }, ids);
    }

    [Fact]
    public void A_full_event_input_keeps_every_original_token_without_a_caption_observation()
    {
        var ids = Enumerable.Repeat(7L, 512).ToArray();
        var types = Enumerable.Repeat(1L, 512).ToArray();
        var (actual, segments) = EventQuery.CaptionObservation(new(ids, types), "甲甲", "甲甲");
        Assert.Same(ids, actual);
        Assert.Same(types, segments);
    }

    [Fact]
    public void Event_contexts_include_the_prefix_and_all_requested_form_occurrences_without_NER_predictions()
    {
        var tokens = new List<BertWordPiece.Token> { new(1, 0, 1), new(1, 1, 3), new(1, 4, 5), new(1, 6, 7), new(1, 7, 9) };
        var probabilities = new float[5, 15];
        for (var i = 0; i < 5; i++) probabilities[i, 0] = 1;
        var states = new TokenStates(tokens, probabilities, new float[,] { { 2 }, { 4 }, { 10 }, { 6 }, { 8 } });
        var found = MentionContexts.EventContexts("A01 X A01", "A01", states);
        Assert.Equal(3, found.GetLength(0));
        Assert.Equal(6, found[0, 0]); Assert.Equal(3, found[1, 0]); Assert.Equal(7, found[2, 0]);
        Assert.Equal(1, found[0, 1]);
        Assert.Equal(1, found[0, 9]); Assert.Equal(0, found[0, 10]);
        Assert.Equal(0, found[1, 9]); Assert.Equal(1, found[1, 10]);
        Assert.Equal(1, MentionContexts.EventContexts("A01 X A01", "missing", states).GetLength(0));
        Assert.Equal(1, MentionContexts.EventContexts("A01 X A01", "", states).GetLength(0));
    }

    [Fact]
    public void Event_query_anchors_follow_the_current_sentence_and_all_repeated_occurrences()
    {
        Assert.Equal(new float[] { 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 1 },
            QueryAnchors.EventAnchors("A one. A two. A three.", "A", "A two.").Cast<float>());
        Assert.Equal(new float[] { 0, 0, 0, 0, 1, 0, 0, 0, 1 },
            QueryAnchors.EventAnchors("A one. unnamed. A two.", "A", "unnamed.").Cast<float>());
        Assert.Equal(new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 1, 1, 0, 0 },
            QueryAnchors.EventAnchors("A one. A two. A one.", "A", "A one.").Cast<float>());
        Assert.All(QueryAnchors.EventAnchors("AB", "AB", "B").Cast<float>(), value => Assert.Equal(0, value));
        Assert.All(QueryAnchors.EventAnchors("A", "A", "missing").Cast<float>(), value => Assert.Equal(0, value));
        Assert.Equal(1, QueryAnchors.EventAnchors("", "", "").GetLength(0));
        Assert.Equal(1, QueryAnchors.EventAnchors("\U00020000 first. \U00020000 next.", "\U00020000", "\U00020000 next.")[2, 0]);
    }
}
