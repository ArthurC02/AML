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

    private static string Told(string sentence) => $"\n報導原句：「{sentence}」[S1]。";

    [Fact]
    public void An_article_about_the_list_person_tells_who_what_the_outcome_and_the_sums()
    {
        Assert.Equal(new Dictionary<string, string?>
        {
            ["P10"] = "某報",
            ["P11"] = "2026-05-20",
            ["P12"] = "名單人物張文華：2026-05-18 臺北地檢署起訴（詐欺；新臺幣500萬元）；2026-05-20 臺北地方法院判決有罪（有期徒刑二年）；報導載明可上訴[S1]。" + Told(Indicted),
            ["P13"] = "張文華（名單人物）：起訴（新臺幣500萬元）；判決有罪（有期徒刑二年）。\n報導所載涉案金額（未認定屬於誰）：犯罪所得新臺幣500萬元。" + NoFirm,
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

        Assert.Equal(Title + "報導中未讀到張文華（名單人物）本人的偵查、起訴、判決等事件[S1]。\n李志強（其他人）：2026-05-19 臺北地方法院判決有罪（洗錢；有期徒刑三年）[S1]。" + Told(sentence), answers["P12"]);
        Assert.Equal("張文華（名單人物）：未讀到本人的案件事件。\n李志強（被告）：判決有罪（有期徒刑三年）。" + NoFirm, answers["P13"]);
        Assert.Equal($"李志強：洗錢（風險類別：洗錢）。\n報導原句：「{sentence}」。", answers["P14"]);
        Assert.Equal("李志強：判決有罪 2026-05-19（原文「昨天」）。" + Procedure, answers["P16"]);
    }

    [Fact]
    public void An_event_whose_person_is_not_settled_is_told_as_such()
    {
        const string sentence = "檢方依洗錢罪起訴李志強，查扣現金新臺幣300萬元";
        var answers = Answered($"張文華出席記者會。{sentence}。");

        Assert.Equal($"{Title}報導提到張文華（名單人物），但所載事件的對象待核，未認定為其本人[S1]。\n對象待核，請看原文：起訴（洗錢）；扣押或凍結（洗錢；新臺幣300萬元）[S1]。{Told(sentence)}", answers["P12"]);
        Assert.Equal("張文華（名單人物）：報導載有案件事件，但對象待核，未認定為其本人。\n對象待核，請看原文：扣押或凍結（新臺幣300萬元）。" + NoFirm, answers["P13"]);
        Assert.Equal((NoAgency, NoDate), (answers["P15"], answers["P16"]));
    }

    [Theory]
    [InlineData("負責人遭逮捕，並遭移送。", "友人遭起訴。", "第 115–150 字：起訴[S1]。", "第 1–41 字：逮捕或拘提（是否已執行，請核對原文）；移送[S1]。")]
    [InlineData("負責人遭逮捕。", "負責人遭逮捕。", "，共 2 處：逮捕或拘提（是否已執行，請核對原文）「負責人遭逮捕」[S1]。")]
    [InlineData("負責人遭逮捕。", "主任遭逮捕。", "第 1–36、110–145 字：逮捕或拘提（是否已執行，請核對原文）[S1]。")]
    [InlineData("負責人遭逮捕，並遭移送。", "", "：逮捕或拘提（是否已執行，請核對原文）；移送[S1]。")]
    public void Events_to_be_checked_are_told_together_for_each_passage_to_open(string first, string second, params string[] told)
    {
        var between = string.Concat(Enumerable.Repeat("市府今日說明活動內容。", 12));

        Assert.Equal(told.Select(line => "對象待核，請看原文" + line), Answered(first + between + second)["P12"]!.Split('\n').Where(line => line.StartsWith("對象待核", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_surname_form_is_not_taken_for_the_list_person()
    {
        Assert.Equal(Title + "報導中未讀到名單人物姓名[S1]。\n張姓男子（與名單人物同姓的匿稱，是否同一人待核）：2026-05-19 逮捕或拘提（是否已執行，請核對原文）（詐欺）；移送（詐欺）[S1]。" + Told("張姓男子涉嫌詐欺，昨日遭警方逮捕，並移送臺北地檢署"),
            Answered("張姓男子涉嫌詐欺，昨日遭警方逮捕，並移送臺北地檢署。")["P12"]);
    }

    [Fact]
    public void A_sentence_that_names_others_too_is_quoted_instead_of_giving_its_offences_and_sentences_to_one()
    {
        const string sentence = "臺北地方法院依詐欺罪判處張文華有期徒刑二年，並依洗錢罪判處被告李志強有期徒刑三年";
        var answers = Answered(sentence + "。");

        Assert.StartsWith("名單人物張文華：臺北地方法院判決有罪[S1]。", answers["P12"], StringComparison.Ordinal);
        Assert.EndsWith(Told(sentence), answers["P12"], StringComparison.Ordinal);
        Assert.StartsWith($"張文華（名單人物）：判決有罪「{sentence}」。\n", answers["P13"], StringComparison.Ordinal);
        Assert.StartsWith("名單人物張文華：同句所載 詐欺、洗錢；該句另載其他人或對象待核的事件，罪名歸屬依下列原句認定。", answers["P14"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("〔記者陳小華／臺北報導〕")]
    [InlineData("（中央社記者陳小華臺北5日電）")]
    public void A_forgery_article_gives_its_fullest_sentence_the_forgery_offences_and_the_sum_gained(string dateline)
    {
        const string sentence = "張文華偽造假扣押命令向3名債主詐得800萬元，臺北地方法院今天依詐欺、行使變造公文書及偽造私文書罪判處張文華有期徒刑3年6月，並沒收犯罪所得800萬元";
        var answers = Answered($"{dateline}{sentence}。法院判處張文華徒刑。");

        Assert.EndsWith(Told(sentence), answers["P12"], StringComparison.Ordinal);
        Assert.DoesNotContain("扣押或凍結", answers["P12"], StringComparison.Ordinal);
        Assert.Contains("\n報導所載涉案金額（未認定屬於誰）：詐得800萬元。", answers["P13"], StringComparison.Ordinal);
        Assert.StartsWith("名單人物張文華：同句所載 詐欺、變造公文書、偽造私文書；", answers["P14"], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("檢方起訴張文華，扣押其名下房地及詐騙所得新臺幣500萬元。", null)]
    [InlineData("檢方起訴張文華，並沒收犯罪所得500萬元。", null)]
    [InlineData("檢方起訴張文華，並查扣詐騙集團現金500萬元。", null)]
    [InlineData("檢方起訴張文華，指他持假扣押命令詐得500萬元。", "詐得500萬元")]
    [InlineData("檢方起訴張文華，指他詐騙3名被害人500萬元、挪用公款20萬元。", "詐騙3名被害人500萬元、挪用公款20萬元")]
    [InlineData("检方起诉张文华，指他诈骗500万元。", "诈骗500万元")]
    [InlineData("檢方起訴張文華，指他詐得新台幣800萬。", "詐得新台幣800萬")]
    [InlineData("檢方起訴張文華，指他詐得800萬人民幣。", "詐得800萬人民幣")]
    [InlineData("檢方起訴張文華，指他詐得1億2千萬元。", "詐得1億2千萬元")]
    [InlineData("檢方起訴張文華，指他詐騙800萬人。", null)]
    public void A_sum_gained_is_quoted_and_a_seized_one_is_left_to_its_event(string text, string? gained)
    {
        var parties = Answered(text)["P13"]!;

        Assert.Equal(gained is not null, parties.Contains("涉案金額", StringComparison.Ordinal));
        Assert.Contains(gained is null ? "" : $"\n報導所載涉案金額（未認定屬於誰）：{gained}。", parties, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("詐欺案起訴", "")]
    [InlineData("詐欺案判刑", "\n對象待核，請看原文：判決有罪（詐欺）[S1]。")]
    public void A_title_that_repeats_the_list_person_s_event_is_not_told_as_unsettled(string title, string line) =>
        Assert.Equal("名單人物張文華：起訴[S1]。" + line + Told("檢方起訴張文華"), Answers(Report(Article($"{title}\n檢方起訴張文華。") with { Title = title }), "B｜")["P12"]);

    [Fact]
    public void An_article_without_dates_or_sums_says_so_and_invents_none()
    {
        var answers = Answered("檢方起訴張文華。");

        Assert.Equal(["某報", "2026-05-20", "名單人物張文華：起訴[S1]。" + Told("檢方起訴張文華"), "張文華（名單人物）：起訴。" + NoFirm, "罪名：未讀出，請看原文。\n報導原句：「檢方起訴張文華」。", NoAgency, NoDate], answers.Values);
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
    public void A_medium_with_a_colon_in_its_name_stays_whole()
    {
        var report = Report(Article("檢方起訴張文華。") with { Publisher = "某報：地方" });

        Assert.Equal("某報：地方", Answers(report, "B｜")["P10"]);
        Assert.Equal("[S1] 某報：地方「投資詐欺案」", Answers(report, "C｜")["P17"]);
    }

    [Fact]
    public void An_article_without_its_medium_or_date_says_so()
    {
        var answers = Answers(Report(Article("檢方起訴張文華。") with { Publisher = null, PublishedOn = null }), "B｜");

        Assert.Equal(("未載明媒體或發布單位", "發布日期：未讀出，請看原文"), (answers["P10"], answers["P11"]));
    }

    [Theory]
    [InlineData("張文華向投資人吸金。", Title + "報導中未讀到張文華（名單人物）本人的偵查、起訴、判決等事件[S1]。\n新聞模型補充（規則未讀出，僅供參考）：張文華 起訴「張文華向投資人吸金。」。")]
    [InlineData("檢方起訴張文華。", "名單人物張文華：起訴[S1]。\n報導原句：「檢方起訴張文華」[S1]。")]
    public void The_model_s_reading_is_added_as_such_only_where_the_rules_read_no_event(string text, string said)
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect" }, (Name, "吸金", "Indictment", 0.9f), (Name, "起訴", "Conviction", 0.9f));

        Assert.Equal(said, Answers(Report(Input([], Article(text)), model), "B｜")["P12"]);
    }

    private const string Applied = "檢方向法院聲請羈押張文華。", Granted = "法院裁定羈押張文華。", Refused = "法院駁回羈押張文華。", Freed = "張文華以十萬元交保。";
    private const string ToCheck = "\n請核對先後順序與原文（新聞模型讀出同一程序的不同狀態，僅供參考）：張文華 ";

    [Theory]
    [InlineData(Name, Applied + Granted, $"{ToCheck}羈押（是否已執行，請核對原文）「{Granted}」；張文華 羈押（已聲請）「{Applied}」。")]
    [InlineData(Name, Granted + Refused, $"{ToCheck}羈押（是否已執行，請核對原文）「{Granted}」；張文華 羈押（報導否定）「{Refused}」。")]
    [InlineData(Name, Granted + "高等法院裁定羈押張文華兩個月。", "")]
    [InlineData(Name, Applied + Freed, "")]
    [InlineData("李志強", "檢方向法院聲請羈押李志強。法院裁定羈押李志強。張文華出席。", "")]
    public void Two_states_of_one_procedure_of_the_list_person_are_shown_together_to_be_checked(string person, string text, string line)
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect", ["李志強"] = "PER-Suspect" },
            (person, "聲請羈押", "Detention-Requested", 0.8f), (person, "裁定羈押", "Detention", 0.9f), (person, "駁回", "Detention-Negated", 0.8f), (person, "交保", "Bail", 0.9f));
        var input = Input([], Article(text));
        var (without, with) = (Answers(Report(input), "B｜"), Answers(Report(input, model), "B｜"));

        Assert.Equal(without["P13"] + line, with["P13"]);
        Assert.Equal(without["P12"], with["P12"]);
    }

    [Fact]
    public void A_question_and_a_statement_of_the_same_words_are_two_quoted_sentences()
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect" }, (Name, "在場？", "Detention-Requested", 0.8f), (Name, "在場。", "Detention", 0.9f));
        var answers = Answers(Report(Input([], Article("張文華在場？張文華在場。")), model), "C｜引用來源 1");

        Assert.Equal("「張文華在場。」\n「張文華在場？」", answers["P19"]);
        Assert.Contains("引用 2 句", answers["P22"], StringComparison.Ordinal);
    }

    [Fact]
    public void The_sentences_of_the_states_are_among_the_quoted_ones()
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { [Name] = "PER-Suspect" }, (Name, "起訴", "Indictment", 0.9f), (Name, "到案", "Indictment-Negated", 0.8f));
        var input = Input([], Article("檢方起訴張文華。張文華今日到案。"));

        Assert.Equal("「檢方起訴張文華」", Answers(Report(input), "C｜引用來源 1")["P19"]);
        Assert.Equal("「檢方起訴張文華」\n「張文華今日到案。」", Answers(Report(input, model), "C｜引用來源 1")["P19"]);
    }
}
