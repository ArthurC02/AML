using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using static Aml.Tests.RulingTexts;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(SourceConditions))]
public class NewsConditionTests
{
    private static readonly SourceProfile ForeignInTheNews = ForeignProfile(new SourceCategory("Adverse Media", null));

    private static SourceCondition Determined(SourceProfile profile, string news) => Assert.Single(SourceConditions.Determine(profile, false, news, TestDates.AsOf));

    [Theory]
    [InlineData("張文華酒駕。", "TW", AmlRelevance.Unrelated)]
    [InlineData("張文華酒駕。", null, AmlRelevance.Uncertain)]
    [InlineData("張文華酒駕，另涉變造私文書。", "TW", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華否認犯行。張文華酒駕被捕。", null, AmlRelevance.Unrelated)]
    public void Relevance_needs_a_jurisdiction_and_the_conduct_in_any_sentence_naming_the_person(string news, string? country, AmlRelevance relevance) =>
        Assert.Equal(relevance, Determined(ForeignInTheNews with { AllegationCountries = country is null ? null : [country] }, news).AmlRelevance);

    [Fact]
    public void A_one_character_alias_names_nobody() =>
        Assert.Equal(AmlRelevance.Uncertain, Determined(ForeignInTheNews with { Names = ["王大同", "陳"] }, "〔記者丙／台北報導〕陳先生酒駕被捕。").AmlRelevance);

    [Fact]
    public void The_later_stage_in_one_clause_wins() =>
        Assert.Equal(LegalStage.Convicted, Determined(ForeignInTheNews, "張文華遭起訴後判處有期徒刑二年").LegalStage);

    [Theory]
    [InlineData("檢察官對張文華為不起訴處分。", LegalStage.Dismissed)]
    [InlineData("張文華獲緩起訴處分。", LegalStage.Dismissed)]
    [InlineData("張文華遭起訴後，檢方撤回起訴。", LegalStage.Dismissed)]
    [InlineData("檢方對張文華不予起訴。", LegalStage.Dismissed)]
    [InlineData("張文華遭檢方聲請簡易判決處刑。", LegalStage.Indicted)]
    [InlineData("張文華涉嫌詐欺遭約談。檢方今偵結起訴七人。", LegalStage.Indicted)]
    [InlineData("張文華涉嫌詐欺。\n起訴罪名\n詐欺取財罪。", LegalStage.Unknown)]
    [InlineData("張文華棄保潛逃，檢方發布通緝。", LegalStage.Unknown)]
    [InlineData("張文華一審判處有期徒刑二年，二審改判無罪。", LegalStage.Acquitted)]
    [InlineData("張文華一審無罪，二審逆轉判刑。", LegalStage.Convicted)]
    [InlineData("張文華一審判刑，二審逆轉無罪。", LegalStage.Acquitted)]
    [InlineData("法院今判張文華有期徒刑三年。", LegalStage.Convicted)]
    [InlineData("張文華被依詐欺罪判1年6月。", LegalStage.Convicted)]
    [InlineData("張文華遭重判十五年。", LegalStage.Convicted)]
    [InlineData("張文華去年遭起訴，今年3月一審判他5年6月。", LegalStage.Convicted)]
    [InlineData("張文華遭判賠三百萬元。", LegalStage.Unknown)]
    [InlineData("張文華審判期間長達三年。", LegalStage.Unknown)]
    [InlineData("張文華誤判三年內景氣。", LegalStage.Unknown)]
    [InlineData("張文華遭起訴，判決前三年的資金流向待查。", LegalStage.Indicted)]
    [InlineData("法院判張文華無罪。", LegalStage.Acquitted)]
    [InlineData("張文華無罪定讞。", LegalStage.Acquitted)]
    [InlineData("法院宣判張文華等三人均無罪。", LegalStage.Acquitted)]
    [InlineData("張文華堅稱無罪。", LegalStage.Unknown)]
    [InlineData("張文華遭起訴，法官難以判斷是否無罪。", LegalStage.Indicted)]
    [InlineData("張文華遭起訴，他主張應判無罪。", LegalStage.Indicted)]
    [InlineData("王小華遭判處有期徒刑一年，李小明獲判無罪。", LegalStage.Unknown)]
    [InlineData("本案經檢察官提起公訴。證人張文華到庭。", LegalStage.Unknown)]
    [InlineData("檢察官對張文華不提起公訴。", LegalStage.Unknown)]
    [InlineData("張文華、李小四、王小五涉嫌吸金，檢調偵辦。檢察官偵查終結，對李小四等3人提起公訴。", LegalStage.Alleged)]
    [InlineData("李小四涉嫌掏空公司，檢調持續偵辦。李小四曾將股票售予張文華。", LegalStage.Unknown)]
    [InlineData("張文華與李小四涉嫌掏空公司。檢調持續偵辦。", LegalStage.Alleged)]
    [InlineData("本署偵辦張姓男子涉嫌詐欺案件，業已偵查終結，認張姓男子犯罪嫌疑重大，依詐欺取財罪嫌提起公訴。", LegalStage.Indicted)]
    [InlineData("本署偵辦張姓男子涉嫌詐欺案件，業已偵查終結，不提起公訴。", LegalStage.Alleged)]
    [InlineData("本院審理張文華被訴洗錢案件，今日宣判，張文華無罪。", LegalStage.Acquitted)]
    [InlineData("張文華遭起訴，法院今日宣判，同案被告李小四獲判無罪。", LegalStage.Indicted)]
    [InlineData("張文華遭起訴，同案被告李小四、王大同，均獲不起訴處分。", LegalStage.Indicted)]
    [InlineData("同案被告李小四遭起訴，張文華則獲不起訴處分。", LegalStage.Dismissed)]
    [InlineData("張文華遭起訴。同案被告李小四、張文華均獲不起訴處分。", LegalStage.Dismissed)]
    [InlineData("被告 張文華\n主　文\n張文華無罪。\n理　由\n不能證明被告犯罪。", LegalStage.Acquitted)]
    [InlineData("主文\n李小四處有期徒刑一年，張文華無罪。\n理由\n略。", LegalStage.Acquitted)]
    [InlineData("主文\n張文華處有期徒刑一年，李小四無罪。\n理由\n略。", LegalStage.Convicted)]
    [InlineData("主文\n李小四、張文華均無罪。\n理由\n略。", LegalStage.Acquitted)]
    [InlineData("主文\n張文華犯詐欺取財罪，處有期徒刑一年。其餘被訴部分無罪。\n理由\n略。", LegalStage.Convicted)]
    [InlineData("主文\n李小四對張文華犯詐欺取財罪，處有期徒刑一年。\n理由\n略。", LegalStage.Unknown)]
    [InlineData("被告 張文華\n主文\n張文華犯如本院附表編號1所示之罪，處如本院附表編號1所示之刑。\n理由\n略。", LegalStage.Convicted)]
    [InlineData("被告 張文華\n主文\n原判決關於張文華處有期徒刑部分撤銷。\n張文華無罪。\n理由\n略。", LegalStage.Acquitted)]
    [InlineData("被告 張文華\n主文\n張文華無罪部分，檢察官上訴駁回。\n理由\n略。", LegalStage.Acquitted)]
    [InlineData("主文\n張文華無罪。\n一、犯罪事實\n檢察官求處張文華有期徒刑二年。", LegalStage.Acquitted)]
    [InlineData("被告 張文華\n主文\n被告無罪。\n理由\n略。", LegalStage.Acquitted)]
    [InlineData("張文華經檢察官提起公訴。\n主文\n上訴駁回。\n理由\n略。", LegalStage.Indicted)]
    [InlineData("被告 張文華\n主文\n本件公訴不受理。\n理由\n起訴書記載之事實，業經判決確定。", LegalStage.Indicted)]
    [InlineData(CodedSoleJudgment + "A05公訴不受理。\n理 由\nA05所涉詐欺犯行，業經檢察官為不起訴處分確定。", LegalStage.Dismissed)]
    [InlineData("被告 李小四\n選任辯護人 張文華律師\n上列被告因詐欺案件，經檢察官起訴，本院調查後判決如下：\n主文\n李小四無罪。\n理由\n略。", LegalStage.Unknown)]
    [InlineData("被告 李小四\n上列被告因詐欺案件，經檢察官起訴，本院判決如下：\n主文\n李小四犯詐欺取財罪，處有期徒刑一年。\n理由\n李小四將款項匯入張文華之帳戶。\n本件起訴程序合法。", LegalStage.Unknown)]
    [InlineData("被告 林美玲\n主文\n林美玲犯詐欺取財罪，處有期徒刑一年。\n理由\n檢察官起訴被告之上開犯行，其中張文華之陳述足以佐證。", LegalStage.Unknown)]
    [InlineData("被告 李小四\n主文\n李小四犯詐欺取財罪，處有期徒刑一年。\n理由\n被告受張文華指示提領款項，爰判處被告有期徒刑一年。", LegalStage.Unknown)]
    [InlineData("被告 李小四\n主文\n李小四犯詐欺取財罪，處有期徒刑一年。\n理由\n共犯張文華業經檢察官另案起訴。", LegalStage.Indicted)]
    [InlineData("被告 李小四\n主文\n李小四犯詐欺取財罪，處有期徒刑一年。\n理由\n共犯張文華業經本院另案判處有期徒刑二年。", LegalStage.Convicted)]
    [InlineData("本院114年度訴字第1號被告張文華詐欺案件，於今日宣判。\n壹、判決主文：\n張文華犯詐欺取財罪，處有期徒刑一年。\n貳、事實及理由摘要：\n被告經檢察官起訴。", LegalStage.Convicted)]
    [InlineData("壹、主文要旨\n張文華無罪。\n貳、理由要旨\n不能證明被告犯罪。", LegalStage.Acquitted)]
    [InlineData("壹、主文摘要:(一審判處有期徒刑4年)\n原判決撤銷。\n張文華共同犯詐欺取財罪，處有期徒刑三年。\n貳、事實摘要:\n略。", LegalStage.Convicted)]
    [InlineData("壹、判決結論:\n張文華犯如附表一「罪名與宣告刑」欄所示之罪，各處如該欄所示之刑。\n貳、事實及理由摘要:\n略。", LegalStage.Convicted)]
    [InlineData("張文華涉詐欺，警方偵辦中。\n判決結果\n法院尚未宣判。", LegalStage.Alleged)]
    [InlineData("被告張文華詐欺案件宣判。\r\n本院判決主文:\r\n一、張文華無罪。\r\n二、李小四處有期徒刑二年。\r\n貳、理由:\r\n略。", LegalStage.Acquitted)]
    [InlineData("壹、判決主文：\n張文華無罪。\n貳、理由\n被告張文華於警詢稱，一審判決被告張文華處有期徒刑三年。", LegalStage.Acquitted)]
    [InlineData("一、判決主文：\n㈠、李小四等法人行為負責人，與王大同、張\n文華等共同犯銀行法之罪，各處如附表所示之刑期。\n二、本院審理認定結果：\n略。", LegalStage.Convicted)]
    [InlineData("一、判決結論：\n㈠ 罪刑部分：\n1. 李小四犯如附件二所示之罪，各處如附件二所示之刑。\n2. 張文華犯如附件二所示之罪，各處如附件二所示之刑。應執行有期徒刑貳拾伍年。\n二、理由：\n略。", LegalStage.Convicted)]
    [InlineData("壹、主文要旨\n一、李小四無罪。\n二、張文華犯交付賄賂等罪，應執行有期徒刑7月，得易科罰金。\n貳、理由要旨\n略。", LegalStage.Convicted)]
    [InlineData("壹、判決結論\n(一)張文華犯收受賄賂罪，處有期徒刑9年6月。\n貳、理由\n略。", LegalStage.Convicted)]
    [InlineData("壹、判決結論\n一、張文華無罪\n二、李小四處有期徒刑二年\n貳、理由\n略。", LegalStage.Acquitted)]
    [InlineData("壹、判決主文（節錄）\n編號 被告 主文內容摘要\n1 張文華\n張文華無罪。\n2 李小四\n李小四犯交付賄賂罪，處有期徒刑1年。\n貳、理由：\n略。", LegalStage.Acquitted)]
    [InlineData("壹、主文要旨\n一、張文華共同犯交付賄賂罪，共4罪。\n貳、事實摘要\n李小四犯詐欺罪。應執行有期徒刑1年。", LegalStage.Unknown)]
    [InlineData("壹、判決主文\n李小四犯詐欺取財罪，處有期徒刑2年。（刑度與原審相同）\n張文華無罪。\n貳、理由\n略。", LegalStage.Acquitted)]
    [InlineData("壹、判決主文\n張文華犯詐欺罪（共2罪）\n處有期徒刑1年。\n貳、理由\n略。", LegalStage.Convicted)]
    [InlineData("壹、主文要旨\nJOHN A. SMITH、張文華、李小四共同犯運輸毒品罪，各處有期徒刑8年。\n貳、事實\n略。", LegalStage.Convicted)]
    [InlineData("壹、主文摘要說明：\n一、參與人張文華犯罪所得新臺幣5萬元沒收。\n貳、理由\n略。", LegalStage.Unknown)]
    [InlineData("本院114年度訴字第1號被告李小四等24人案件，於今日宣判。\n壹、判決主文：\n㈠李小四等15人各犯發展組織罪，各處有期徒刑7年（編號1）、5年（編號2至3）。\n貳、犯罪事實摘要：\n李小四（編號1）、張文華（編號16）共同吸收成員。", LegalStage.Unknown)]
    [InlineData("本院114年度訴字第1號被告李小四等24人案件，於今日宣判。\n壹、判決主文：\n李小四處有期徒刑7年，扣案如附表編號2至3所示之物沒收。\n貳、犯罪事實摘要：\n張文華（編號3）涉案。", LegalStage.Unknown)]
    [InlineData("本院114年度國審訴字第5號被告張文華傷害致死案件，於今日宣判，判決主文：「張文華犯傷害致死罪，處有期徒刑九年。」\n一、事實摘要\n略。", LegalStage.Convicted)]
    [InlineData("壹、本院判決摘要：\n本院審理113年度國審重訴字第6號被告張文華殺人案件，於今日宣判。\n貳、判決理由摘要：\n一、經本院認被告張文華犯殺人罪，處有期徒刑14年。", LegalStage.Convicted)]
    [InlineData("壹、本院判決摘要：\n本院審理115年度上訴字第1546號被告張文華(下稱被告)殺人案件，於今日宣判。被告前經臺灣苗栗地方法院以其犯殺人罪，判處有期徒刑19年。被告不服提起上訴。\n貳、判決理由摘要：\n本件被告上訴，為無理由，爰駁回其上訴。", LegalStage.Convicted)]
    [InlineData("本院審理114年度金重訴字第25號被告李小四等人洗錢案件於今日宣判。\n壹、各被告之罪名及刑度：\n一、李小四共同犯洗錢罪，處有期徒刑9月。\n二、張文華被訴部分，公訴不受理；其餘被訴部分無罪。\n貳、理由：\n略。", LegalStage.Acquitted)]
    [InlineData("本院審理114年度訴字第6號被告李小四、張文華貪污案件，經合議庭判決①被告李小四無罪，及②被告張文華犯詐取財物罪，處有期徒刑10月。", LegalStage.Convicted)]
    [InlineData("本院114年度訴字第1號被告張文華詐欺案件，於今日宣判。\n一審判決被告張文華處有期徒刑2年，本院撤銷原判決，改判被告張文華無罪。", LegalStage.Acquitted)]
    [InlineData("本院114年度訴字第1號被告張文華詐欺案件，於今日宣判。\n被告張文華無罪。\n本院另判決被告李小四處有期徒刑。", LegalStage.Acquitted)]
    [InlineData("本院114年度訴字第1號被告張文華、李小四詐欺案件，於今日宣判。\n被告\n張文華\n李小四\n本院判決被告李小四處有期徒刑2年，被告張文華無罪。", LegalStage.Acquitted)]
    [InlineData("被告張文華因詐欺案件，前經臺灣臺北地方法院判決「張文華犯詐欺取財罪，處有期徒刑一年」，被告不服提起上訴。\n壹、本院判決主文：\n上訴駁回。\n貳、理由：\n略。", LegalStage.Convicted)]
    [InlineData("台灣高等法院113年度上訴字第5號審理，今日宣判。\n被告張文華遭檢方起訴，檢察官請求處有期徒刑五年，法院尚在審理。", LegalStage.Indicted)]
    public void Legal_stage_from_news(string news, LegalStage expected)
    {
        var c = Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf));
        Assert.Equal(expected, c.LegalStage);
        Assert.Equal(c.LegalStage == LegalStage.Unknown, c.LegalStageBasis is null);
    }

    [Theory]
    [InlineData(OrderedJudgment, LegalStage.Convicted, StageBasis.OrderUnderHeading)]
    [InlineData("張文華遭起訴，一審遭判處有期徒刑一年。", LegalStage.Convicted, StageBasis.Keyword)]
    [InlineData("檢方偵辦後，張文華涉嫌詐欺。", LegalStage.Alleged, StageBasis.UnderInvestigation)]
    public void Legal_stage_basis_from_news(string news, LegalStage expectedStage, string expectedBasis)
    {
        var c = Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf));
        Assert.Equal((expectedStage, expectedBasis), (c.LegalStage, c.LegalStageBasis));
    }

    private const string CodedSoleJudgment = "臺灣臺北地方法院刑事判決\n公 訴 人 臺灣臺北地方檢察署檢察官\n被 告 張文華\n上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n";

    [Theory]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，警方依公共危險罪移送。", AmlRelevance.Unrelated)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕肇事逃逸致人於死。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華遭警方約談。同車友人王大同酒駕被捕。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，並涉竊盜。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，另涉違反證券交易法。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，另涉圖利。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華企圖利用媒體散布謠言，涉妨害名譽。", AmlRelevance.Unrelated)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕撞倒自行車手。", AmlRelevance.Unrelated)]
    [InlineData("〔記者丙／台北報導〕張文華肇事。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，並恐嚇路人。", AmlRelevance.Unrelated)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，並涉恐嚇取財。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，並恐嚇被害人交付財物。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕，並涉妨害自由。", AmlRelevance.Unrelated)]
    [InlineData("〔記者丙／台北報導〕張文華酒駕後涉加重妨害自由。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華犯重傷害罪。", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華 drunk driving; his skills were noted.", AmlRelevance.Unrelated)]
    [InlineData("〔記者丙／台北報導〕張文華 drunk driving, later kidnapped a pedestrian.", AmlRelevance.Uncertain)]
    [InlineData("〔記者丙／台北報導〕張文華drunk driving, Killed a pedestrian.", AmlRelevance.Uncertain)]
    public void Relevance_from_news(string news, AmlRelevance expected) =>
        Assert.Equal(expected, Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf)).AmlRelevance);

}
