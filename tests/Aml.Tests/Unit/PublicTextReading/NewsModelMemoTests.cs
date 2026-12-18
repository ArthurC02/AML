using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The news models' memo for one analysis (NewsModelMemo, watchlist-and-adverse-information.md#three-readers).</summary>
[Unit(typeof(NewsModelMemo))]
public sealed class NewsModelMemoTests
{
    private sealed class Model : INewsModel
    {
        public int Tags { get; private set; }
        public int EventCalls { get; private set; }
        public string Version => "test";
        public IReadOnlyList<TaggedSpan> Tag(string text) { Tags++; return [new(0, 3, "PER-Suspect")]; }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            EventCalls++;
            return [.. pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["Indictment"] = 0.9f })];
        }
    }

    private static readonly (string, string)[] Pairs = [("張文華", "張文華遭起訴。")];

    [Fact]
    public void A_reader_not_stopped_and_the_memo_share_each_answer()
    {
        var model = new Model();
        var memo = new NewsModelMemo(model);
        var reader = memo.Until(CancellationToken.None);

        Assert.Same(reader.Tag("張文華遭起訴。"), memo.Tag("張文華遭起訴。"));
        Assert.Same(reader.Events("張文華遭起訴。", Pairs), memo.Events("張文華遭起訴。", Pairs));
        Assert.Same(reader.Events("張文華遭起訴。另案。", Pairs), memo.Events("張文華遭起訴。另案。", Pairs));
        Assert.Equal("test", reader.Version);
        // The same pairs from another text are another question.
        Assert.Equal((1, 2), (model.Tags, model.EventCalls));
    }

    private sealed class WithEvidence(IEventEvidenceModels? evidence) : INewsModel
    {
        public string Version => "test";
        public IEventEvidenceModels? EventEvidence => evidence;
        public IReadOnlyList<TaggedSpan> Tag(string text) => [];
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) => [];
    }

    [Fact]
    public void Without_evidence_models_the_memo_and_a_reader_have_none()
    {
        var memo = new NewsModelMemo(new WithEvidence(null));

        Assert.Null(memo.EventEvidence);
        Assert.Null(memo.Until(CancellationToken.None).EventEvidence);
    }

    [Fact]
    public void Vectors_and_earlier_context_are_asked_once_an_input_and_the_rest_each_time()
    {
        var fake = new FakeEventEvidence();
        var memo = new NewsModelMemo(new WithEvidence(fake));
        var evidence = memo.Until(CancellationToken.None).EventEvidence!;

        Assert.Same(evidence.Vectors("張文華遭起訴。"), memo.EventEvidence!.Vectors("張文華遭起訴。"));
        evidence.Vectors("張文華遭羈押。");
        Assert.Same(evidence.InEarlierContext("張文華", "遭起訴。", "張文華涉詐欺。"), evidence.InEarlierContext("張文華", "遭起訴。", "張文華涉詐欺。"));
        evidence.InEarlierContext("張文華遭", "起訴。", "張文華涉詐欺。");
        evidence.SubjectReader([1], 0);
        evidence.SubjectReader([1], 0);

        Assert.Equal((2, 2, 2), (fake.CallsTo("Vectors"), fake.CallsTo("InEarlierContext"), fake.CallsTo("SubjectReader")));
        Assert.Equal((fake.Version, fake.AdditionBar), (evidence.Version, evidence.AdditionBar));
    }
}
