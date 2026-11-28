using Aml.Core.Ports;
using Aml.Services;

namespace Aml.Tests.Unit.Cases;

/// <summary>The news models' memo for one analysis (NewsModelMemo, watchlist-and-adverse-information.md#three-readers).</summary>
public sealed class NewsModelMemoTests
{
    private sealed class Model : INewsModel
    {
        public int Tags { get; private set; }
        public int Events1 { get; private set; }
        public string Version => "test";
        public IReadOnlyList<TaggedSpan> Tag(string text) { Tags++; return [new(0, 3, "PER-Suspect")]; }
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            Events1++;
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
        Assert.Throws<OperationCanceledException>(() => stopped.Events(Pairs));
        Assert.Throws<OperationCanceledException>(() => stopped.Events("張文華遭起訴。", Pairs));
        Assert.Equal((0, 0), (model.Tags, model.Events1));

        Assert.Equal(new TaggedSpan(0, 3, "PER-Suspect"), Assert.Single(memo.Tag("張文華遭起訴。")));
        Assert.Equal(0.9f, Assert.Single(memo.Events(Pairs))["Indictment"]);
        Assert.Equal((1, 1), (model.Tags, model.Events1));
    }

    [Fact]
    public void A_reader_not_stopped_and_the_memo_share_each_answer()
    {
        var model = new Model();
        var memo = new NewsModelMemo(model);
        var reader = memo.Until(CancellationToken.None);

        Assert.Same(reader.Tag("張文華遭起訴。"), memo.Tag("張文華遭起訴。"));
        Assert.Same(reader.Events(Pairs), memo.Events(Pairs));
        Assert.Same(reader.Events("張文華遭起訴。", Pairs), memo.Events("張文華遭起訴。", Pairs));
        Assert.Equal("test", reader.Version);
        // The pairs alone and the pairs with their text are two questions; the default text overload asks the first.
        Assert.Equal((1, 2), (model.Tags, model.Events1));
    }
}
