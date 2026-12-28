using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.SentenceReader;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(CountedDetention))]
public sealed class CountedDetentionTests
{
    private const string ListOfSix = Name + "、" + Rival + "、吳小莉、張子豪、許文正及周雅雯";
    private const string Roster = ListOfSix + "共六人遭起訴。";
    private const string Order = Rival + "等六人均遭羈押。";

    private static FakeNewsModel Tagger => new(NewsModelInputs.Suspects(ListOfSix.Split('、', '及')));

    private static SentenceReader Reader(float score, bool shared = true, bool conflict = false) => new((form, sentence) =>
    {
        if (sentence.Contains('\n')) return [];
        if (sentence.EndsWith("起訴。", StringComparison.Ordinal) && (shared || form != Name)) return new() { ["Indictment"] = .9f };
        if (!sentence.EndsWith("羈押。", StringComparison.Ordinal)) return [];
        var labels = new Dictionary<string, float> { ["Detention"] = form == Name ? score : .9f };
        if (conflict && form == Name) labels["Detention-Requested"] = .7f;
        return labels;
    })
    { Tagger = Tagger };

    [Theory]
    [InlineData(Roster, Order, true)]
    [InlineData(Roster, Rival + "等六名犯罪嫌疑人經某地方法院裁定羈押。", true)]
    [InlineData(Roster, Rival + "等六名犯罪嫌疑人的共犯經法院裁定羈押。", false)]
    [InlineData(Roster + "另案處理。", Order, false)]
    [InlineData(Roster, Rival + "等五人均遭羈押。", false)]
    [InlineData(Roster, Rival + "等六人聲請羈押。", false)]
    [InlineData(Roster, Rival + "等六人有半數遭羈押。", false)]
    [InlineData(Roster, Rival + "等六人出庭，法院裁定羈押。", false)]
    [InlineData(ListOfSix + "遭起訴。", Order, false)]
    [InlineData(ListOfSix + "共七人遭起訴。", Order, false)]
    [InlineData(ListOfSix + "涉嫌詐騙六人遭起訴。", Order, false)]
    [InlineData(Name + "先到場。" + Rival + "、吳小莉、張子豪、許文正及周雅雯等六人遭起訴。", Order, false)]
    [InlineData(Roster + Roster, Order, false)]
    [InlineData(Roster + Order, Order, false)]
    public void Only_a_matching_complete_roster_can_carry_a_counted_detention(string before, string action, bool expected) =>
        Assert.Equal(expected ? [Stated(NewsEventType.Detention, .4, action)] : [],
            Reader(.4f).Read("案情如下。" + before + action).Where(e => e.Type == NewsEventType.Detention));

    [Theory]
    [InlineData("案情如下。", "羈押", false)]
    [InlineData("", "羈押", true)]
    [InlineData("", "羈禁", true)]
    public void An_incomplete_roster_neither_adds_nor_removes_the_models_detention(string intro, string step, bool kept)
    {
        var action = Rival + "等五人均遭" + step + "。";
        var reader = new SentenceReader((_, s) => s switch
        {
            _ when s.Contains(action, StringComparison.Ordinal) => new() { ["Detention"] = .9f },
            Roster => new() { ["Indictment"] = .9f },
            _ => [],
        })
        { Tagger = Tagger };
        var events = reader.Read(intro + Roster + action);
        Assert.Contains(Stated(NewsEventType.Indictment, .9, Roster), events);
        Assert.Equal(kept ? [Stated(NewsEventType.Detention, .9, action)] : [], events.Where(e => e.Type == NewsEventType.Detention));
    }

    [Fact]
    public void An_order_the_model_cannot_read_whole_adds_nothing()
    {
        var reader = Reader(.8f);
        reader.EventInputFits = (_, _) => false;
        Assert.DoesNotContain(reader.Read("案情如下。" + Roster + Order), e => e.Type == NewsEventType.Detention);
    }

    [Theory]
    [InlineData(.39f, true, false)]
    [InlineData(.8f, false, false)]
    [InlineData(.8f, true, true)]
    public void A_count_cannot_replace_the_persons_own_usable_answers(float score, bool shared, bool conflict) =>
        Assert.DoesNotContain(Reader(score, shared, conflict).Read("案情如下。" + Roster + Order),
            e => e.Type == NewsEventType.Detention && e.Certainty == NewsCertainty.Stated);
}
