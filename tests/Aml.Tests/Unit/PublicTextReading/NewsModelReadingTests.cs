using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.NewsModelInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading))]
public class NewsModelReadingTests
{
    [Fact]
    public void The_event_model_receives_the_same_whole_source_as_the_tagger()
    {
        const string text = "陳春蘭到庭。第二句。";
        var model = new SentenceReader((_, _) => []);
        model.Read(text);
        Assert.Equal(text, model.Document);
    }

    [Fact]
    public void An_organisation_is_asked_about_only_in_the_sentence_that_names_it()
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { ["ACME"] = "ORG-Suspect" });
        NewsModelReading.Read("ACME event。second sentence。", [], model);
        Assert.Equal(1, model.Classifications);
    }

    [Theory]
    [InlineData("陳小華指控王大明。法院判處有期徒刑。", "PER-Victim", NewsEventType.Conviction)]
    [InlineData("陳小華到場辯護。法院判處有期徒刑。王大明遭起訴。併科罰金。", "PER-Other", NewsEventType.Fine)]
    public void Only_a_suspect_is_carried_over_to_the_next_sentence_even_when_another_is_named_first(string text, string other, NewsEventType carried)
    {
        var r = Read(text, new() { ["王大明"] = Suspect, ["陳小華"] = other },
            ("陳小華", "判處", "Conviction", 0.9f), ("王大明", carried == NewsEventType.Fine ? "罰金" : "判處", carried.ToString(), 0.9f));

        Assert.Equal([carried], r.Steps("王大明"));
        Assert.Empty(r.Steps("陳小華"));
    }

    [Fact]
    public void An_event_is_listed_when_at_least_one_sentence_likely_says_it_with_the_most_likely_sentence()
    {
        var r = Read("王大明遭聲押。法院裁定王大明無羈押必要！王大明有詐欺前科", Suspects("王大明"),
            ("王大明", "聲押", "Detention-Requested", 0.62f),
            ("王大明", "無羈押", "Detention-Negated", 0.914f),
            ("王大明", "無羈押", "Detention-Requested", 0.40f),
            ("王大明", "聲押", "Bail", 0.25f),
            ("王大明", "前科", "Bail", 0.25f),
            ("王大明", "前科", "prior", 0.41f),
            ("王大明", "前科", "Conviction", 0.39f),
            ("王大明", "前科", "NotALabel", 0.9f));

        Assert.Equal(
        [
            (NewsEventType.Detention, NewsCertainty.Negated, 0.91, "法院裁定王大明無羈押必要！"),
            (NewsEventType.Detention, NewsCertainty.Requested, 0.77, "王大明遭聲押。"),
            (NewsEventType.Bail, NewsCertainty.Stated, 0.44, "王大明遭聲押。"),
            (NewsEventType.PriorRecord, NewsCertainty.Stated, 0.41, "王大明有詐欺前科"),
        ], Assert.Single(r.Entities).Events.Select(v => (v.Type, v.Certainty, v.Probability, v.Quote)));
    }

    [Fact]
    public void Events_equally_likely_are_listed_by_type_then_certainty()
    {
        var r = Read("王大明遭逮捕並移送偵辦。", Suspects("王大明"),
            ("王大明", "逮捕", "Referral", 0.9f), ("王大明", "逮捕", "Arrest", 0.9f), ("王大明", "逮捕", "Investigation-Negated", 0.9f),
            ("王大明", "逮捕", "Investigation", 0.9f));

        Assert.Equal(
            [(NewsEventType.Investigation, NewsCertainty.Stated), (NewsEventType.Investigation, NewsCertainty.Negated), (NewsEventType.Arrest, NewsCertainty.Stated),
             (NewsEventType.Referral, NewsCertainty.Stated)],
            Assert.Single(r.Entities).Events.Select(v => (v.Type, v.Certainty)));
    }

    [Fact]
    public void A_judgments_closing_formula_is_not_classified()
    {
        var model = new FakeNewsModel(Suspects("王大明"),
            ("王大明", "處有期徒刑", "Conviction", 0.9f), ("王大明", "判決如主文", "Fine", 0.9f), ("王大明", "裁定如主文", "Bail", 0.9f));

        var r = NewsModelReading.Read("被告王大明處有期徒刑1年。據上論斷，依刑事訴訟法第299條第1項前段，判決如主文。依刑事訴訟法第121條，裁定如主文",
            ["王大明"], model);

        Assert.Equal(1, model.Classifications);
        Assert.Equal([NewsEventType.Conviction], r.Steps("王大明"));
    }

    [Fact]
    public void A_quote_is_cut_at_200_units_but_never_inside_a_surrogate_pair()
    {
        var sentence = "王大明" + new string('甲', 196) + "\U00020000" + "遭起訴";
        var r = Read(sentence, Suspects("王大明"), ("王大明", "起訴", "Indictment", 0.9f));

        Assert.Equal(sentence[..199], Assert.Single(Assert.Single(r.Entities).Events).Quote);
    }

    [Theory]
    [InlineData(0.97f, 0.9f, false)]
    [InlineData(0.6f, 0.9f, true)]
    [InlineData(0.96f, 0.99f, true)]
    [InlineData(0.97f, 0.97f, false)]
    public void An_appeal_filed_and_dismissed_is_the_dismissal_alone(float dismissed, float filed, bool keepsFiled) =>
        AppealsAre("", (dismissed, filed), keepsFiled);

    [Theory]
    [InlineData("本院113年度上訴字第4號詐欺案件於今日宣判。", false)]
    [InlineData("〔記者丙／台北報導〕", true)]
    public void In_a_court_release_a_sure_dismissal_is_the_appeal_however_sure_the_filing(string head, bool keepsFiled) =>
        AppealsAre(head, (0.96f, 0.99f), keepsFiled);

    private static void AppealsAre(string head, (float Dismissed, float Filed) sure, bool keepsFiled)
    {
        var r = Read(head + "王大明不服提起上訴。本院駁回之。", Suspects("王大明"),
            ("王大明", "提起上訴", "Appeal", sure.Filed), ("王大明", "駁回", "Appeal-Negated", sure.Dismissed));

        Assert.Equal(keepsFiled ? [NewsCertainty.Stated, NewsCertainty.Negated] : [NewsCertainty.Negated],
            Assert.Single(r.Entities).Events.Where(v => v.Type == NewsEventType.Appeal).Select(v => v.Certainty).Order());
    }

    [Fact]
    public void A_defendant_the_order_sentences_or_acquits_has_only_the_fine_and_confiscation_the_order_states()
    {
        string[] names = ["王大明", "陳小華", "林小美"];
        var r = Read("被 告 王大明\n陳小華\n林小美\n主 文\n王大明犯詐欺罪，處有期徒刑一年，併科新臺幣十萬元罰金。扣案手機沒收。"
            + "陳小華犯詐欺罪，處有期徒刑六月，如易科罰金，以一千元折算一日，扣案現金不予沒收。林小美無罪。\n理 由\n犯罪所得應予沒收並科罰金。", Suspects(names),
            [.. names.SelectMany(n => new[] { (n, "應予沒收", "Fine", 0.9f), (n, "應予沒收", "Confiscation", 0.9f) }), ("陳小華", "應予沒收", "Detention", 0.9f)]);

        Assert.Equal([NewsEventType.Confiscation, NewsEventType.Fine], r.Steps("王大明"));
        Assert.Equal([NewsEventType.Detention], r.Steps("陳小華"));
        Assert.Empty(r.Steps("林小美"));
    }

    [Theory]
    [InlineData("被 告 王大明\n主 文\n上訴駁回。\n理 由\n")]
    [InlineData("被 告 王大明\n主 文\n王大明犯詐欺罪，處有期徒刑一年。")]
    [InlineData("王大明犯詐欺罪，處有期徒刑一年。\n理 由\n")]
    [InlineData("被 告 王大明\n主 文\n王大明扣案手機沒收。\n理 由\n")]
    public void Without_an_order_that_decides_the_defendant_the_models_fine_and_confiscation_stay(string head)
    {
        var r = Read(head + "犯罪所得應予沒收並科罰金。", Suspects("王大明"),
            ("王大明", "犯詐欺罪", "Conviction", 0.9f), ("王大明", "應予沒收", "Fine", 0.9f), ("王大明", "應予沒收", "Confiscation", 0.9f));

        Assert.Equal([NewsEventType.Confiscation, NewsEventType.Fine], r.Steps("王大明").Where(t => t != NewsEventType.Conviction));
    }

    [Fact]
    public void An_organisation_is_not_arrested_or_detained()
    {
        var r = Read("大明公司遭搜索並遭羈押。", new() { ["大明公司"] = "ORG-Suspect" },
            ("大明公司", "搜索", "Search", 0.9f), ("大明公司", "羈押", "Detention", 0.9f), ("大明公司", "羈押", "Arrest", 0.9f));

        Assert.Equal([NewsEventType.Search], r.Steps("大明公司"));
    }

    [Fact]
    public void The_digest_carries_the_readout_only_when_a_model_is_given()
    {
        var news = NewsDigestInputs.News("王大明遭起訴。");

        Assert.Null(NewsDigestInputs.DigestOf(news).Model);
        Assert.Equal(["王大明"], NewsDigestInputs.DigestOf(news, new FakeNewsModel(Suspects("王大明"))).Model!.Entities.Select(e => e.Name));
    }
}
