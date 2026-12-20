using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The log of one reading's event answers (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(AnswerLog))]
public sealed class AnswerLogTests
{
    private sealed class Model(FakeEventEvidence evidence) : INewsModel
    {
        public string Version => "ner:test ev:test";
        public Func<string, string, bool>? EventInputFits { get; } = (_, _) => true;
        public IEventEvidenceModels? EventEvidence => evidence;
        public int Answers { get; set; } = -1;
        public IReadOnlyList<TaggedSpan> Tag(string text) => [new(0, 3, "PER-Suspect")];

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            [.. Enumerable.Repeat((IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["Arrest"] = .7f, ["prior"] = .2f },
                Answers < 0 ? pairs.Count : Answers)];
    }

    [Fact]
    public void Answers_are_logged_in_label_order_with_the_first_asking_marked()
    {
        var log = new AnswerLog(new Model(new FakeEventEvidence()));

        log.Events("t", []);
        log.Events("t", [("張文華", "張文華遭逮捕。")]);
        log.Events("t", [("張文華", "張文華遭羈押。"), ("文華", "文華遭羈押。")]);

        Assert.Equal([("張文華", "張文華遭逮捕。", true), ("張文華", "張文華遭羈押。", false), ("文華", "文華遭羈押。", false)],
            log.Answers.Select(a => (a.Mention, a.Sentence, a.First)));
        var expected = new float[26];
        expected[3] = .7f;
        expected[24] = .2f;
        Assert.Equal(expected, log.Answers[0].Probabilities);
    }

    [Fact]
    public void Answers_not_one_a_question_are_not_logged()
    {
        var model = new Model(new FakeEventEvidence()) { Answers = 1 };
        var log = new AnswerLog(model);

        var answers = log.Events("t", [("張文華", "甲。"), ("張文華", "乙。")]);

        Assert.Single(answers);
        Assert.Empty(log.Answers);
    }

    [Fact]
    public void Everything_else_is_passed_through()
    {
        var evidence = new FakeEventEvidence();
        var model = new Model(evidence);
        var log = new AnswerLog(model);

        Assert.Equal(("ner:test ev:test", model.EventInputFits, (IEventEvidenceModels?)evidence), (log.Version, log.EventInputFits, ((INewsModel)log).EventEvidence));
        Assert.Equal([new TaggedSpan(0, 3, "PER-Suspect")], log.Tag("張文華"));
    }
}
