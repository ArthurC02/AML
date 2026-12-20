using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.Stages;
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

    [Fact]
    public void A_reader_not_stopped_shares_the_memos_earlier_context_answers()
    {
        var fake = new FakeEventEvidence();
        var memo = new NewsModelMemo(new WithEvidence(fake));

        var first = memo.EventEvidence!.InEarlierContext("張文華", "遭起訴。", "張文華涉詐欺。");
        var second = memo.Until(CancellationToken.None).EventEvidence!.InEarlierContext("張文華", "遭起訴。", "張文華涉詐欺。");

        Assert.Same(first, second);
        Assert.Equal(1, fake.CallsTo("InEarlierContext"));
    }

    [Fact]
    public void Each_evidence_member_asked_twice_with_one_input_reaches_the_models_once_if_kept_and_twice_if_not()
    {
        var fake = new FakeEventEvidence();
        var evidence = new NewsModelMemo(new WithEvidence(fake)).EventEvidence!;

        for (var i = 0; i < 2; i++) AskEveryMember(evidence);

        Assert.Equal(new Dictionary<string, int>
        {
            ["Tokens"] = 2,
            ["Vectors"] = 1,
            ["InEarlierContext"] = 1,
            ["SubjectReader"] = 2,
            ["CastReader"] = 2,
            ["Participants"] = 2,
            ["EarlierParticipants"] = 2,
            ["Owner"] = 2,
            ["Addition"] = 2,
        }, Members.ToDictionary(m => m, fake.CallsTo));
    }

    private static readonly string[] Members = ["Tokens", "Vectors", "InEarlierContext", "SubjectReader", "CastReader", "Participants", "EarlierParticipants", "Owner", "Addition"];

    private static void AskEveryMember(IEventEvidenceModels evidence)
    {
        evidence.Tokens("張文華遭起訴。");
        evidence.Vectors("張文華遭起訴。");
        evidence.InEarlierContext("張文華", "遭起訴。", "張文華涉詐欺。");
        evidence.SubjectReader([1], 0);
        evidence.CastReader([1], 0);
        evidence.Participants([], 0, 0);
        evidence.EarlierParticipants([], 0, 0);
        evidence.Owner([], 0);
        evidence.Addition([]);
    }

    private sealed class SynchronousReader : IStageReader
    {
        public string Name => "llm";
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => null;
    }

    [Fact]
    public void A_reading_with_a_reader_asked_ahead_gets_a_memo_whose_evidence_keeps_the_vectors()
    {
        var fake = new FakeEventEvidence();
        var model = new WithEvidence(fake);
        var ahead = new BudgetedStageReader("llm", (_, _, _) => null, TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(90), (_, _, _, _) => Task.FromResult<StageAnswer?>(null));

        var memo = Assert.IsType<NewsModelMemo>(NewsModelMemo.ForReading(model, [ahead], asksModels: true));
        memo.EventEvidence!.Vectors("張文華遭起訴。");
        memo.EventEvidence!.Vectors("張文華遭起訴。");

        Assert.Equal(1, fake.CallsTo("Vectors"));
        Assert.Same(model, NewsModelMemo.ForReading(model, [ahead], asksModels: false));
        Assert.Same(model, NewsModelMemo.ForReading(model, [new SynchronousReader()], asksModels: true));
    }
}
