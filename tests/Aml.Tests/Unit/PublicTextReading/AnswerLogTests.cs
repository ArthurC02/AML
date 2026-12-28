using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(AnswerLog))]
public sealed class AnswerLogTests
{
    [Fact]
    public void Answers_are_logged_in_label_order_with_the_first_asking_marked()
    {
        var log = new AnswerLog(new SentenceReader((_, _) => new() { ["Arrest"] = .7f, ["prior"] = .2f }));

        log.Events([]);
        log.Events([("張文華", "張文華遭逮捕。")]);
        log.Events([("張文華", "張文華遭羈押。"), ("文華", "文華遭羈押。")]);

        Assert.Equal([("張文華", "張文華遭逮捕。", true), ("張文華", "張文華遭羈押。", false), ("文華", "文華遭羈押。", false)],
            log.Answers.Select(a => (a.Mention, a.Sentence, a.First)));
        var expected = new float[26];
        expected[3] = .7f;
        expected[24] = .2f;
        Assert.Equal(expected, log.Answers[0].Probabilities);
    }
}
