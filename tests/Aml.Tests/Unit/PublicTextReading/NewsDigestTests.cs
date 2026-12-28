using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class NewsDigestTests
{
    [Fact]
    public void Reads_the_profile_person_events_and_slots_into_a_cited_summary()
    {
        var d = Digest("臺北地檢署偵辦王大明涉嫌詐欺、洗錢案，王大明於2026年5月6日遭起訴，涉案金額新台幣300萬元。");

        var person = Assert.Single(d.People);
        Assert.Equal(("王大明", NewsMatch.ProfileName, 2), (person.Name, person.Match, person.Mentions));
        Assert.Equal([NewsEventType.Investigation, NewsEventType.Indictment], d.Events.Select(e => e.Type));
        var indictment = d.Events[1];
        Assert.Equal((NewsCertainty.Stated, "王大明", NewsMatch.ProfileName, "2026年5月6日", "臺北地檢署", "新台幣300萬元"),
            (indictment.Certainty, indictment.Actor, indictment.ActorMatch, indictment.Date, indictment.Agency, indictment.Amount));
        Assert.Equal(["詐欺", "洗錢"], indictment.Offences);
        Assert.Null(d.Events[0].Date);
        Assert.Equal(
        [
            "某報報導「測試新聞」[S2]。",
            "報導人物：王大明（名單人物）。",
            "王大明：臺北地檢署偵辦或調查（詐欺、洗錢；新台幣300萬元）；2026-05-06 臺北地檢署起訴（詐欺、洗錢；新台幣300萬元）[S2]。",
        ], d.Summary);
    }

    [Theory]
    [InlineData("臺北地院判王大明有期徒刑五年，可上訴。", false)]
    [InlineData("法院裁定王大明羈押，得抗告。", false)]
    [InlineData("王大明遭判處有期徒刑3年，可上訴，王大明已提起上訴。", true)]
    [InlineData("王大明不服判決上訴。", true)]
    public void An_appealable_ruling_is_not_an_appeal(string news, bool appeal) =>
        Assert.Equal(appeal, Digest(news).Events.Any(e => e.Type == NewsEventType.Appeal));

    [Theory]
    [InlineData("王大明尚未被起訴。", NewsEventType.Indictment, NewsCertainty.Negated)]
    [InlineData("王大明恐遭起訴。", NewsEventType.Indictment, NewsCertainty.Hedged)]
    [InlineData("檢方向法院聲請羈押王大明。", NewsEventType.Detention, NewsCertainty.Requested)]
    [InlineData("檢方聲請羈押王大明獲准。", NewsEventType.Detention, NewsCertainty.Stated)]
    [InlineData("檢方聲請法院准予羈押王大明。", NewsEventType.Detention, NewsCertainty.Requested)]
    [InlineData("法院尚未裁准檢方羈押王大明的聲請。", NewsEventType.Detention, NewsCertainty.Requested)]
    [InlineData("檢方聲請羈押王大明遭駁回。", NewsEventType.Detention, NewsCertainty.Negated)]
    [InlineData("王大明是否遭起訴仍未定。", NewsEventType.Indictment, NewsCertainty.Hedged)]
    [InlineData("檢方不排除王大明遭羈押。", NewsEventType.Detention, NewsCertainty.Hedged)]
    [InlineData("一旦罪證確鑿，王大明即遭羈押。", NewsEventType.Detention, NewsCertainty.Hedged)]
    [InlineData("若無意外，但王大明已遭羈押。", NewsEventType.Detention, NewsCertainty.Stated)]
    [InlineData("法院裁定王大明停止羈押。", NewsEventType.Bail, NewsCertainty.Stated)]
    [InlineData("法院裁定王大明不予羈押。", NewsEventType.Detention, NewsCertainty.Negated)]
    public void Negation_hedging_and_requests_are_kept_apart(string news, NewsEventType type, NewsCertainty certainty)
    {
        var e = Assert.Single(Digest(news).Events, e => e.Type == type);
        Assert.Equal((certainty, "王大明"), (e.Certainty, e.Actor));
    }

    [Fact]
    public void Quoted_speech_holds_no_event_but_names_still_count()
    {
        var d = Digest("王大明說：「我從來沒有被起訴，也沒有被羈押」。");
        Assert.Empty(d.Events);
        Assert.Equal("王大明", Assert.Single(d.People).Name);
        Assert.Equal("報導中未讀到偵查、起訴、判決等事件。", d.Summary[^1]);
    }

    [Fact]
    public void A_conviction_carries_its_penalty_and_a_pronoun_its_person()
    {
        var d = Digest("王大明涉嫌洗錢。他一審被判處有期徒刑3年6月。");
        var conviction = Assert.Single(d.Events, e => e.Type == NewsEventType.Conviction);
        Assert.Equal(("王大明", "有期徒刑3年6月"), (conviction.Actor, conviction.Penalty));
        Assert.Empty(conviction.Offences);
    }

    [Fact]
    public void An_event_with_nobody_named_says_so()
    {
        var d = Digest("警方昨（6）日搜索公司，帶回帳冊。");
        var search = Assert.Single(d.Events);
        Assert.Equal((NewsEventType.Search, null, "昨（6）日"), (search.Type, search.Actor, search.Date));
        Assert.Equal("未指明對象：昨（6）日 搜索[S2]。", d.Summary[^1]);
    }

    [Fact]
    public void A_quote_is_cut_at_200_characters_without_splitting_a_surrogate_pair()
    {
        var d = Digest(new string('甲', 199) + "𠀀" + "遭起訴。");
        Assert.Equal(new string('甲', 199) + "…", Assert.Single(d.Events).Quote);
    }

    [Theory]
    [InlineData("據了解，王大明已遭約談。", NewsSource.UnnamedSource)]
    [InlineData("判決指出，王大明判處有期徒刑2年。", NewsSource.Court)]
    [InlineData("檢方調查，王大明遭約談。", NewsSource.Investigators)]
    [InlineData("王大明否認遭約談。", NewsSource.Defence)]
    [InlineData("據了解，案情複雜，但王大明已遭約談。", NewsSource.Media)]
    [InlineData("王大明遭約談。", NewsSource.Media)]
    [InlineData("王大明否認犯行，法院仍依詐欺罪判處有期徒刑2年。", NewsSource.Media)]
    public void Whose_claim_an_event_is_comes_from_the_cue_before_it(string news, NewsSource source) =>
        Assert.Equal(source, Digest(news).Events[^1].Source);

    [Fact]
    public void Offences_carry_risk_categories_and_slots_their_request_and_finality()
    {
        var d = Digest("王大明涉嫌內線交易及洗錢遭起訴，檢方具體求刑8年。");
        var indictment = Assert.Single(d.Events);
        Assert.Equal(["MARKET_ABUSE", "MONEY_LAUNDERING"], indictment.OffenceCategories);
        Assert.Equal("8年", indictment.RequestedPenalty);
        Assert.Equal("五年", Assert.Single(Digest("檢方起訴王大明等三人，求刑各五年。").Events).RequestedPenalty);
        Assert.Equal("6年", Assert.Single(Digest("檢方起訴王大明、李小華，求處有期徒刑各6年。").Events).RequestedPenalty);

        var final = Assert.Single(Digest("王大明詐欺案判處有期徒刑3年，緩刑5年，全案定讞。").Events, e => e.Type == NewsEventType.Conviction);
        Assert.True(final.Final);
        Assert.Equal("有期徒刑3年，緩刑5年", final.Penalty);
        Assert.False(Assert.Single(Digest("王大明判處有期徒刑3年，可上訴。").Events, e => e.Type == NewsEventType.Conviction).Final);
        Assert.False(Assert.Single(Digest("王大明案尚未定讞。").Events).Final);
        Assert.Equal("有期徒刑8年", Assert.Single(Digest("檢方求處有期徒刑10年，法院判處王大明有期徒刑8年。").Events, e => e.Type == NewsEventType.Conviction).Penalty);
    }

    [Theory]
    [InlineData("王大明企圖利用媒體散布謠言，遭起訴妨害名譽。", "")]
    [InlineData("王大明酒駕撞倒自行車手，遭起訴。", "")]
    [InlineData("王大明涉嫌圖利罪遭起訴。", "CORRUPTION")]
    [InlineData("王大明擔任詐騙集團車手遭起訴。", "FRAUD")]
    public void An_everyday_word_holding_an_offence_word_gives_no_offence(string news, string categories) =>
        Assert.Equal(categories, string.Join(",", Assert.Single(Digest(news).Events).OffenceCategories));

    [Theory]
    [InlineData("王大明涉嫌恐嚇取財遭起訴。", "恐嚇取財", "EXTORTION")]
    [InlineData("王大明涉嫌恐嚇鄰居遭起訴。", "恐嚇", "")]
    public void A_threat_carries_no_category_extortion_of_property_does(string news, string offences, string categories)
    {
        var e = Assert.Single(Digest(news).Events);
        Assert.Equal((offences, categories), (string.Join(",", e.Offences), string.Join(",", e.OffenceCategories)));
    }

    [Theory]
    [InlineData("檢方向法院聲請羈押王大明。", "聲請羈押（僅聲請，非裁定）")]
    [InlineData("檢方向法院聲請羈押王大明。法院裁定王大明羈押禁見。", "聲請羈押（僅聲請，非裁定）；羈押")]
    [InlineData("檢方向法院聲請羈押王大明。王大明另案遭羈押。", "聲請羈押（僅聲請，非裁定）；羈押")]
    public void A_request_stays_in_the_summary_and_claims_no_outcome(string news, string events) =>
        Assert.Equal($"王大明：{events}[S2]。", Digest(news).Summary[^1]);
}
