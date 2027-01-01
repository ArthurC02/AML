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
            "王大明：臺北地檢署偵辦或調查（詐欺、洗錢）；2026-05-06 臺北地檢署起訴（詐欺、洗錢；新台幣300萬元）[S2]。",
        ], d.Summary);
    }

    [Theory]
    [InlineData("回复讯息|重复讯息|回复讯号|重複訊息|簡訊問候|資訊問題|視訊問診|宣傳喚起|合約談判|參與租約談判|参与租约谈判|參與條約談判",
        "接受复讯|接受複訊|複訊號稱投資老師的人|接受訊問|訊問診所負責人|簡短訊問|視訊訊問|遭傳喚|傳喚起訴書所列證人|传唤起诉书所列证人|遭約談|配合約談|約談判決確定的人|約談判讀影像的技師|約談判斷失誤的員警|约谈判读影像的技师", NewsEventType.Questioning)]
    [InlineData("部落網站|跌落網路", "落網|及幹部落網|落網路過民眾圍觀", NewsEventType.Arrest)]
    [InlineData("提交保證書|繳交保險費|提交保护令|工具保養|家具保固", "獲交保|繳交保證金|具保|交保全案|具保管轄法院許可", NewsEventType.Bail)]
    [InlineData("提起訴訟|提起訴願|發起訴求", "遭起訴|起訴求刑五年|起訴願意認罪的人", NewsEventType.Indictment)]
    [InlineData("線上訴求|網路上訴說|晚上訴苦|變更一審見解", "上訴|不服上訴|上訴求處重刑|上訴求輕判|上訴說明理由|更一審", NewsEventType.Appeal)]
    [InlineData("沒收到通知|没收到|沒收到手機簡訊|沒收到庭通知|没收到庭通知|稱沒收到庭期通知|表示沒收到手寫信|表示沒收到手術通知|表示沒收到手錶", "遭沒收|沒收到庭被告的犯罪所得|沒收到手的贓款|沒收入庫|沒收取得之財物|没收取得之财物|沒收入帳款項|沒收費用|沒收據以犯罪之物|沒收到案時查扣之物", NewsEventType.Confiscation)]
    [InlineData("偽造臺北地院假扣押命令|交付假的假扣押裁定|偽造檢察官扣押命令", "假扣押命令送達|偽造文書案遭扣押現金|偽造文書後遭扣押命令|偽造印章並扣押執行命令|涉偽造文書案法院扣押裁定", NewsEventType.AssetRestraint)]
    public void A_cue_inside_a_longer_everyday_word_is_no_event(string everyday, string cues, NewsEventType type)
    {
        bool Tells(string words) => Digest($"被告王大明{words}。").Events.Any(e => e.Type == type);
        Assert.Equal([], everyday.Split('|').Where(Tells));
        Assert.Equal([], cues.Split('|').Where(c => !Tells(c)));
    }

    [Theory]
    [InlineData("扣押金飾二十件|扣押金條|扣押金塊|扣押金錢|扣押金融帳戶|扣押金額達三百萬元|扣押金|扣押金饰二十件|扣押金融账户", NewsEventType.AssetRestraint)]
    [InlineData("法院收押金融詐欺犯|法院收押金融诈欺犯|收押租屋處逮獲的人", NewsEventType.Detention)]
    [InlineData("移送辦理|送辦公司負責人", NewsEventType.Referral)]
    [InlineData("搜索引擎公司", NewsEventType.Search)]
    [InlineData("於福建立案", NewsEventType.Investigation)]
    public void A_cue_before_its_own_object_stays_an_event(string cues, NewsEventType type) =>
        Assert.Equal([], cues.Split('|').Where(c => Digest($"檢方{c}王大明。").Events.All(e => e.Type != type)));

    [Theory]
    [InlineData("檢方對王大明聲請羈押反駁回應。", NewsCertainty.Requested)]
    [InlineData("檢方對王大明聲請羈押的消息不准确。", NewsCertainty.Requested)]
    [InlineData("檢方對王大明聲請羈押遭駁回確定。", NewsCertainty.Negated)]
    public void A_refusal_word_inside_a_longer_everyday_word_refuses_nothing(string news, NewsCertainty certainty) =>
        Assert.Equal(certainty, Assert.Single(Digest(news).Events, e => e.Type == NewsEventType.Detention).Certainty);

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

    [Theory]
    [InlineData("有期徒刑6月")]
    [InlineData("有期徒刑2年")]
    [InlineData("有期徒刑3年6月")]
    public void A_penalty_is_read_in_years_in_months_or_in_both(string penalty) =>
        Assert.Equal(penalty, Assert.Single(Digest($"王大明因詐欺遭法院判處{penalty}。").Events, e => e.Type == NewsEventType.Conviction).Penalty);

    [Fact]
    public void A_conviction_carries_its_penalty_and_a_pronoun_shows_nobody()
    {
        var d = Digest("王大明涉嫌洗錢。他一審被判處有期徒刑3年6月。");
        var conviction = Assert.Single(d.Events, e => e.Type == NewsEventType.Conviction);
        Assert.Equal((null, "有期徒刑3年6月"), (conviction.Actor, conviction.Penalty));
        Assert.Empty(conviction.Offences);
    }

    [Fact]
    public void An_impersonal_event_says_that_its_sentence_names_nobody()
    {
        var d = Digest("警方昨（6）日搜索公司。");
        var search = Assert.Single(d.Events);
        Assert.Equal((NewsEventType.Search, null, NewsActorBlank.NotNamed, "昨（6）日"), (search.Type, search.Actor, search.ActorBlank, search.Date));
        Assert.Equal("本句未指明對象：昨（6）日 搜索[S2]。", d.Summary[^1]);
    }

    [Theory]
    [InlineData("他遭起訴。")]
    [InlineData("某男子遭起訴。")]
    [InlineData("檢方起訴被告。")]
    [InlineData("法院裁定闕小華羈押。")]
    [InlineData("王大明的帳戶遭凍結。")]
    [InlineData("警方搜索公司，帶回一人。")]
    [InlineData("記者獲悉遭起訴。")]
    public void An_event_the_reader_cannot_settle_stands_in_its_own_section_with_the_quote(string news)
    {
        var d = Digest(news);
        Assert.Equal((null, null, NewsActorBlank.Unresolved), (d.Events[0].Actor, d.Events[0].ActorMatch, d.Events[0].ActorBlank));
        Assert.StartsWith("對象待核，請看原文：", d.Summary[^1], StringComparison.Ordinal);
        Assert.Contains($"「{news.TrimEnd('。')}」", d.Summary[^1], StringComparison.Ordinal);
        Assert.DoesNotContain("闕小華", string.Join("", d.Events.Select(e => e.Actor)), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_unresolved_events_of_one_kind_stay_two()
    {
        var d = Digest("他遭起訴。某男子遭起訴。");
        Assert.Equal(2, d.Events.Count);
        Assert.Equal("對象待核，請看原文：起訴「他遭起訴」；起訴「某男子遭起訴」[S2]。", d.Summary[^1]);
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

        var final = Assert.Single(Digest("法院判處王大明有期徒刑3年，緩刑5年，全案定讞。").Events, e => e.Type == NewsEventType.Conviction);
        Assert.True(final.Final);
        Assert.Equal("有期徒刑3年，緩刑5年", final.Penalty);
        Assert.False(Assert.Single(Digest("王大明判處有期徒刑3年，可上訴。").Events, e => e.Type == NewsEventType.Conviction).Final);
        Assert.False(Assert.Single(Digest("王大明案尚未定讞。").Events).Final);
        Assert.Equal("有期徒刑8年", Assert.Single(Digest("檢方求處有期徒刑10年，法院判處王大明有期徒刑8年。").Events, e => e.Type == NewsEventType.Conviction).Penalty);
    }

    [Theory]
    [InlineData("王大明企圖利用媒體散布謠言，遭起訴妨害名譽。", "")]
    [InlineData("王大明酒駕撞倒自行車手，遭起訴。", "")]
    [InlineData("王大明違背信用原則遭起訴。", "")]
    [InlineData("王大明涉嫌背信罪遭起訴。", "BREACH_OF_TRUST")]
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
    [InlineData("檢方向法院聲請羈押王大明。法院裁定王大明羈押禁見。", $"聲請羈押（僅聲請，非裁定）；羈押{Ruled}")]
    [InlineData("檢方向法院聲請羈押王大明。王大明另案遭羈押。", $"聲請羈押（僅聲請，非裁定）；羈押{ToCheck}")]
    public void A_request_stays_in_the_summary_and_claims_no_outcome(string news, string events) =>
        Assert.Equal($"王大明：{events}[S2]。", Digest(news).Summary[^1]);

    private const string ToCheck = "（是否已執行，請核對原文）", Ruled = "（報導載明准許，非執行）", Refused = "（報導載明駁回或不准）";

    [Theory]
    [InlineData("法院裁定王大明羈押禁見。", $"羈押{Ruled}")]
    [InlineData("王大明遭警方逮捕。", $"逮捕或拘提{ToCheck}")]
    [InlineData("法院裁定王大明不予羈押。", $"未羈押{Refused}")]
    [InlineData("檢方不排除王大明遭羈押。", "羈押（報導為推測、條件或疑問）")]
    [InlineData("法院裁定王大明羈押禁見。法院裁定王大明不予羈押。", $"羈押{Ruled}；未羈押{Refused}")]
    [InlineData("檢方起訴王大明。", "起訴")]
    public void Only_a_detention_or_arrest_of_no_stated_step_asks_whether_it_was_carried_out(string news, string events) =>
        Assert.Equal($"王大明：{events}[S2]。", Digest(news).Summary[^1]);
}
