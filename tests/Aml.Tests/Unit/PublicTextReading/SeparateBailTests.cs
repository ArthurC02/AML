using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.SentenceReader;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(SeparateBail))]
public sealed class SeparateBailTests
{
    private const string Detained = "其中被告" + Name + "經法院裁定羈押";
    private const string Others = "其餘被告三人均以五萬元交保。";
    private const string SplitOrder = Detained + "，" + Others;

    private static SentenceReader Reader(float detention = .85f, bool conflict = false, float other = 0) => new((_, s) =>
    {
        if (!s.Contains('押')) return new() { ["Bail"] = other };
        var answer = new Dictionary<string, float> { ["Bail"] = .9f, ["Detention"] = detention };
        if (conflict) answer["Detention-Requested"] = .7f;
        return answer;
    });

    private static int Bails(IEnumerable<NewsModelEvent> events) => events.Count(e => e.Type == NewsEventType.Bail);

    [Theory]
    [InlineData(SplitOrder, 0)]
    [InlineData("其中主嫌" + Name + "等 2 人均經地院裁定收押禁見，其餘 3 名被告各以10萬元交保。", 0)]
    [InlineData("除" + Name + "於緝獲歸案時經臺灣臺中地方法院裁定羈押，餘" + Rival + "等人分別以3萬至8萬元交保。", 0)]
    [InlineData("除" + Name + "經法院裁定羈押，餘" + Rival + "等餐飲業者均以新臺幣（下同）三萬至五萬元交保。", 0)]
    [InlineData("除" + Name + "經法院裁定羈押，餘" + Rival + "等人均代為繳納三萬元交保。", 1)]
    [InlineData(Detained + "，" + Rival + "以五萬元交保。", 1)]
    [InlineData(Detained + "，其餘被告三人均獲交保。", 1)]
    [InlineData("原審另案改裁，" + SplitOrder, 1)]
    [InlineData(Detained + "，餘" + Name + "等人分別以五萬元交保。", 1)]
    [InlineData(Detained + "，餘匿名者等人分別以五萬元交保。", 1)]
    [InlineData("其中" + Name + "與" + Rival + "經法院裁定羈押，" + Others, 1)]
    [InlineData("其中" + Name + "經檢方聲請羈押，" + Others, 1)]
    [InlineData("其中" + Name + "獲五萬元交保，" + SplitOrder, 1)]
    [InlineData("主文\n理由\n" + SplitOrder, 1)]
    public void Only_the_remainder_gets_cash_bail_in_an_explicit_split_order(string text, int bails)
    {
        var events = Reader().Read(text);
        Assert.Contains(events, e => e.Type == NewsEventType.Detention);
        Assert.Equal(bails, Bails(events));
    }

    [Fact]
    public void A_relation_only_mention_gets_neither_disposition() =>
        Assert.Empty(Reader().Read("其中" + Name + "之夫經法院裁定羈押，" + Others));

    [Theory]
    [InlineData(.4f, false, 0)]
    [InlineData(.39f, false, 1)]
    [InlineData(.8f, true, 1)]
    public void A_split_order_requires_unambiguous_detention_support(float score, bool conflict, int bails) =>
        Assert.Equal(bails, Bails(Reader(score, conflict).Read(SplitOrder)));

    [Fact]
    public void A_split_order_the_model_cannot_read_whole_changes_nothing()
    {
        var reader = Reader();
        reader.EventInputFits = (_, _) => false;
        Assert.Equal(1, Bails(reader.Read(SplitOrder)));
    }

    [Theory]
    [InlineData(.8f, 1)]
    [InlineData(.3f, 1)]
    [InlineData(.1f, 0)]
    public void Other_bail_readings_can_support_the_same_person(float score, int bails) =>
        Assert.Equal(bails, Bails(Reader(other: score).Read(Name + "另案交保。" + SplitOrder + Name + "獲准具保。")));

    [Fact]
    public void A_long_ruling_keeps_the_named_recipient_and_does_not_rely_on_the_short_quote()
    {
        var text = new string('文', 210) + "，除" + Name + "經法院裁定羈押，餘" + Rival + "等人均以五萬元交保。";
        var reading = NewsModelReading.Read(text, [Name], Reader());
        Assert.Equal(0, Bails(reading.Entities.Single(e => e.Name == Name).Events));
        Assert.Contains(Stated(NewsEventType.Bail, .9, new string('文', 200)), reading.Entities.Single(e => e.Name == Rival).Events);
    }
}
