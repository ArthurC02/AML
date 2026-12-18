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
}
