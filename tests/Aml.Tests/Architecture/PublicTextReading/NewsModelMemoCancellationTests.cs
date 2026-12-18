using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>
/// The news models' memo for one analysis (NewsModelMemo, watchlist-and-adverse-information.md#three-readers): a
/// stopped reader asks nothing, and its stop is not kept as an answer.
/// </summary>
[Architecture(typeof(NewsModelMemo))]
public sealed class NewsModelMemoCancellationTests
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
    public void A_stopped_reader_asks_nothing_and_its_stop_is_not_kept_as_an_answer()
    {
        var model = new Model();
        var memo = new NewsModelMemo(model);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var stopped = memo.Until(stop.Token);

        Assert.Throws<OperationCanceledException>(() => stopped.Tag("張文華遭起訴。"));
        Assert.Throws<OperationCanceledException>(() => stopped.Events("張文華遭起訴。", Pairs));
        Assert.Equal((0, 0), (model.Tags, model.EventCalls));

        Assert.Equal(new TaggedSpan(0, 3, "PER-Suspect"), Assert.Single(memo.Tag("張文華遭起訴。")));
        Assert.Equal(0.9f, Assert.Single(memo.Events("張文華遭起訴。", Pairs))["Indictment"]);
        Assert.Equal((1, 1), (model.Tags, model.EventCalls));
    }

    [Fact]
    public void A_stop_is_taken_at_the_next_evidence_call()
    {
        var evidence = new FakeEventEvidence();
        var memo = new NewsModelMemo(new FakeNewsModel(new Dictionary<string, string>()) { EventInputFits = (_, _) => true, EventEvidence = evidence });
        using var stop = new CancellationTokenSource();
        var stopped = memo.Until(stop.Token).EventEvidence!;

        stopped.Tokens("張文華遭起訴。");
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() => stopped.Vectors("張文華遭起訴。"));
        Assert.Throws<OperationCanceledException>(() => stopped.SubjectReader([1], 0));
        Assert.Equal((1, 0, 0), (evidence.CallsTo("Tokens"), evidence.CallsTo("Vectors"), evidence.CallsTo("SubjectReader")));
    }
}
