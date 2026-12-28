using Aml.Core.Cases.Report;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.ReviewedNews;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class ReviewNewsAnswersTests
{
    private const string Indicted = "臺北地檢署2026年5月18日依詐欺罪起訴張文華，犯罪所得新臺幣500萬元", Convicted = "臺北地方法院今天判處張文華有期徒刑二年，可上訴";
    private const string NoFirm = "\n涉案公司或機構：未讀出，請看原文。", NoPlace = "行為發生地：未讀出，請看原文。", Procedure = "\n以上是偵查、起訴、判決等程序的日期；行為發生日期未讀出。";
    private const string NoAgency = "承辦或裁判機關：未讀出，請看原文。\n" + NoPlace, NoDate = "事件日期：未讀出，請看原文。", Title = "報導標題「投資詐欺案」。";

    private static Dictionary<string, string?> Answered(string text) => Answers(Report(Article(text)), "B｜新聞 1　P10–P16");

    [Fact]
    public void An_article_about_the_list_person_tells_who_what_the_outcome_and_the_sums()
    {
        Assert.Equal(new Dictionary<string, string?>
        {
            ["P10"] = "某報",
            ["P11"] = "2026-05-20",
            ["P12"] = "名單人物張文華：2026-05-18 臺北地檢署起訴（詐欺；新臺幣500萬元）；2026-05-20 臺北地方法院判決有罪（有期徒刑二年）；報導載明可上訴[S1]。",
            ["P13"] = "張文華（名單人物）：起訴（新臺幣500萬元）；判決有罪（有期徒刑二年）。" + NoFirm,
            ["P14"] = $"名單人物張文華：詐欺（風險類別：詐欺）。\n報導原句：「{Indicted}」「{Convicted}」。",
            ["P15"] = "報導所載承辦或裁判機關：臺北地檢署、臺北地方法院（機關所在，不是當事人地址）。\n" + NoPlace,
            ["P16"] = "名單人物張文華：起訴 2026-05-18（原文「2026年5月18日」）；判決有罪 2026-05-20（原文「今天」）。" + Procedure,
        }, Answered($"{Indicted}。{Convicted}。"));
    }

    [Fact]
    public void Another_person_s_event_is_never_told_as_the_list_person_s()
    {
        const string sentence = "臺北地方法院昨天依洗錢罪判處被告李志強有期徒刑三年";
        var answers = Answered($"張文華出席記者會。{sentence}。");

        Assert.Equal(Title + "報導中未讀到張文華（名單人物）本人的偵查、起訴、判決等事件[S1]。\n李志強（其他人）：2026-05-19 臺北地方法院判決有罪（洗錢；有期徒刑三年）[S1]。", answers["P12"]);
        Assert.Equal("張文華（名單人物）：未讀到本人的案件事件。\n李志強（被告）：判決有罪（有期徒刑三年）。" + NoFirm, answers["P13"]);
        Assert.Equal($"李志強：洗錢（風險類別：洗錢）。\n報導原句：「{sentence}」。", answers["P14"]);
        Assert.Equal("李志強：判決有罪 2026-05-19（原文「昨天」）。" + Procedure, answers["P16"]);
    }

    [Fact]
    public void An_event_whose_person_is_not_settled_is_told_as_such()
    {
        const string sentence = "檢方依洗錢罪起訴李志強，查扣現金新臺幣300萬元";
        var answers = Answered($"張文華出席記者會。{sentence}。");

        Assert.Equal($"{Title}報導提到張文華（名單人物），但所載事件的對象待核，未認定為其本人[S1]。\n對象待核，請看原文：起訴（洗錢）、扣押或凍結（洗錢；新臺幣300萬元）「{sentence}」[S1]。", answers["P12"]);
        Assert.Equal("張文華（名單人物）：未讀到本人的案件事件。\n對象待核，請看原文：扣押或凍結（新臺幣300萬元）。" + NoFirm, answers["P13"]);
        Assert.Equal((NoAgency, NoDate), (answers["P15"], answers["P16"]));
    }

    [Fact]
    public void A_surname_form_is_not_taken_for_the_list_person()
    {
        Assert.Equal(Title + "報導中未讀到名單人物姓名[S1]。\n張姓男子（與名單人物同姓的匿稱，是否同一人待核）：2026-05-19 逮捕或拘提（詐欺）；移送（詐欺）[S1]。",
            Answered("張姓男子涉嫌詐欺，昨日遭警方逮捕，並移送臺北地檢署。")["P12"]);
    }

    [Fact]
    public void A_sentence_that_names_others_too_is_quoted_instead_of_giving_its_offences_and_sentences_to_one()
    {
        const string sentence = "臺北地方法院依詐欺罪判處張文華有期徒刑二年，並依洗錢罪判處被告李志強有期徒刑三年";
        var answers = Answered(sentence + "。");

        Assert.StartsWith($"名單人物張文華：臺北地方法院判決有罪「{sentence}」[S1]。", answers["P12"], StringComparison.Ordinal);
        Assert.StartsWith($"張文華（名單人物）：判決有罪「{sentence}」。\n", answers["P13"], StringComparison.Ordinal);
        Assert.StartsWith("名單人物張文華：同句所載 詐欺、洗錢；該句另載其他人或對象待核的事件，罪名歸屬依下列原句認定。", answers["P14"], StringComparison.Ordinal);
    }

    [Fact]
    public void An_article_without_dates_or_sums_says_so_and_invents_none()
    {
        var answers = Answered("檢方起訴張文華。");

        Assert.Equal(["某報", "2026-05-20", "名單人物張文華：起訴[S1]。", "張文華（名單人物）：起訴。" + NoFirm, "罪名：未讀出，請看原文。\n報導原句：「檢方起訴張文華」。", NoAgency, NoDate], answers.Values);
    }

    [Fact]
    public void An_article_without_an_event_gives_its_title_and_what_was_not_read()
    {
        var answers = Answered("張文華出席公司活動。");

        Assert.Equal(Title + "報導中未讀到張文華（名單人物）本人的偵查、起訴、判決等事件[S1]。", answers["P12"]);
        Assert.Equal("罪名：未讀出，請看原文。\n行為手法：未讀出，請看原文（報導標題「投資詐欺案」）。", answers["P14"]);
    }

    [Theory]
    [InlineData(2026, null, null, "2026（只載到年）")]
    [InlineData(2026, 5, null, "2026-05（只載到月）")]
    public void A_publication_date_keeps_its_precision(int year, int? month, int? day, string said) =>
        Assert.Equal(said, Answers(Report(Article("檢方起訴張文華。") with { PublishedOn = new PartialDate(year, month, day) }), "B｜")["P11"]);

    [Fact]
    public void An_article_without_its_medium_or_date_says_so()
    {
        var answers = Answers(Report(Article("檢方起訴張文華。") with { Publisher = null, PublishedOn = null }), "B｜");

        Assert.Equal(("未載明媒體或發布單位", "發布日期：未讀出，請看原文"), (answers["P10"], answers["P11"]));
    }

    [Theory]
    [InlineData("張文華向投資人吸金。", Title + "報導中未讀到張文華（名單人物）本人的偵查、起訴、判決等事件[S1]。\n新聞模型補充（規則未讀出，僅供參考）：張文華 起訴「張文華向投資人吸金。」。")]
    [InlineData("檢方起訴張文華。", "名單人物張文華：起訴[S1]。")]
    public void The_model_s_reading_is_added_as_such_only_where_the_rules_read_no_event(string text, string said)
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect" }, (Name, "吸金", "Indictment", 0.9f), (Name, "起訴", "Conviction", 0.9f));

        Assert.Equal(said, Answers(Report(Input([], Article(text)), model), "B｜")["P12"]);
    }
}
