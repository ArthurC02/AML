using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Tests.RulingTexts;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(SourceConditions), typeof(DispositionPolicy))]
public class ScreeningPolicyTests
{
    private static ScreenedSubject Subject(params string[] nationality) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), nationality.Length == 0 ? ["TW"] : nationality,
            null, null, null, null, [], []);

    private static SourceProfile Profile(string category, string? sub = null, OfficialListEntry? list = null,
        IReadOnlyList<ProfileRole>? roles = null, params string[] citizenship) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], citizenship.Length == 0 ? ["TW"] : citizenship, [], [new SourceCategory(category, sub)], [],
            roles ?? [], [], list, [], []);

    private static HitResult Analyze(SourceProfile p, ListFlags? flags = null, DateOnly? asOf = null) =>
        CaseAnalyzer.Analyze(new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, false, flags)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []), asOf ?? TestDates.AsOf).Hits[0];

    private static ListFlags Flags(FlagValue pep = FlagValue.Missing, FlagValue blacklist = FlagValue.Missing) => new(pep, blacklist, FlagValue.Missing);

    private static IdentityResult Identity(IdentityDecision decision = IdentityDecision.Review) =>
        new(new Dictionary<EvidenceGroup, Evidence>(), null, 6, decision, []);

    private static SourceCondition Condition(ListType type, ConditionStatus status = ConditionStatus.Hit, LegalStage stage = LegalStage.Unknown,
        AmlRelevance? relevance = null, ConditionBasis basis = ConditionBasis.CategoryMapping, params string[] codes) =>
        new(type, status, basis, [], stage, relevance, SourceConditions.PolicyVersion, codes);

    [Theory]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Sanctions Lists", null, "SDN List", "Sanction:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Special Interest Person (SIP)", "Fraud", "UN Sanctions List", "Sanction:Hit,AdverseMedia:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Politically Exposed Person", null, "UN Sanctions List", "Sanction:Hit,Pep:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Relative or Close Associate (RCA)", "Spouse", "EU Sanctions Regime", "Sanction:Hit,Rca:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Yes, false, "Politically Exposed Person", null, null, "Unknown:Unknown,Pep:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.No, false, "Sanctions Lists", null, null, "Sanction:Unknown")]
    [InlineData(FlagValue.Missing, FlagValue.No, false, "Special Interest Person (SIP)", "Fraud", "UN Sanctions List", "Sanction:Unknown,AdverseMedia:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.No, false, "Politically Exposed Person", null, null, "Unknown:NotHit,Pep:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Unparseable, false, "Sanctions Lists", null, "SDN List", "Sanction:Unknown")]
    [InlineData(FlagValue.Missing, FlagValue.Unparseable, false, "Relative or Close Associate (RCA)", "Spouse", null, "Unknown:Unknown,Rca:Hit")]
    [InlineData(FlagValue.Yes, FlagValue.Missing, false, "Politically Exposed Person", null, null, "Pep:Hit")]
    [InlineData(FlagValue.Yes, FlagValue.Missing, false, "Special Interest Person (SIP)", "Fraud", null, "Pep:Hit,AdverseMedia:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Missing, true, "Relative or Close Associate (RCA)", "Spouse", null, "Rca:Hit")]
    [InlineData(FlagValue.Missing, FlagValue.Missing, true, "Politically Exposed Person", null, null, "Pep:Hit,Rca:Hit")]
    [InlineData(FlagValue.No, FlagValue.Yes, true, "Sanctions Lists", null, "SDN List", "Pep:NotHit,Sanction:Hit,Rca:Hit")]
    [InlineData(FlagValue.No, FlagValue.Missing, false, "Sanctions Lists", null, "SDN List", "Pep:NotHit,Sanction:Hit")]
    [InlineData(FlagValue.No, FlagValue.No, false, "Relative or Close Associate (RCA)", "Spouse", null, "Pep:NotHit,Unknown:NotHit,Rca:Hit")]
    public void source_conditions_decision_table(FlagValue pep, FlagValue blacklist, bool isRca, string category, string? sub, string? list, string expected)
    {
        var entry = list is null ? null : new OfficialListEntry("UN", list, "Active", null);
        var conditions = SourceConditions.Determine(Profile(category, sub, entry), isRca, null, TestDates.AsOf, Flags(pep, blacklist));
        Assert.Equal(expected, string.Join(",", conditions.Select(c => $"{c.Type}:{c.Status}")));
    }

    [Fact]
    public void a_flag_with_a_value_still_wins_over_its_category()
    {
        var pep = Analyze(Profile("Politically Exposed Person"), Flags(pep: FlagValue.No)).Conditions.Single(c => c.Type == ListType.Pep);
        Assert.Equal(ConditionStatus.NotHit, pep.Status);
        Assert.Contains(SourceConditions.FlagCategoryConflict, pep.ReasonCodes);
    }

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
    public void legal_stage_from_news(string news, LegalStage expected)
    {
        var c = Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf));
        Assert.Equal(expected, c.LegalStage);
        Assert.Equal(c.LegalStage == LegalStage.Unknown, c.LegalStageBasis is null);
    }

    [Theory]
    [InlineData(OrderedJudgment, LegalStage.Convicted, StageBasis.OrderUnderHeading)]
    [InlineData("張文華遭起訴，一審遭判處有期徒刑一年。", LegalStage.Convicted, StageBasis.Keyword)]
    [InlineData("檢方偵辦後，張文華涉嫌詐欺。", LegalStage.Alleged, StageBasis.UnderInvestigation)]
    public void legal_stage_basis_from_news(string news, LegalStage expectedStage, string expectedBasis)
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
    public void relevance_from_news(string news, AmlRelevance expected) =>
        Assert.Equal(expected, Assert.Single(SourceConditions.Determine(Profile("Adverse Media"), false, news, TestDates.AsOf)).AmlRelevance);

    [Theory]
    [InlineData(false, "判定為 PEP（條件狀態 NOT_HIT，RCA 超出法定範圍（RCA_OUTSIDE_STATUTORY_SCOPE）、旗標與類別矛盾（FLAG_CATEGORY_CONFLICT））、RCA（RCA 超出法定範圍（RCA_OUTSIDE_STATUTORY_SCOPE）；旗標與類別矛盾（FLAG_CATEGORY_CONFLICT））；")]
    [InlineData(true, "判定為 PEP、RCA（RCA 旗標（IS_RCA_FLAG））；")]
    public void the_summary_names_every_reason_code_of_every_condition(bool isRca, string expected)
    {
        var p = isRca ? Profile("Politically Exposed Person")
            : Profile("Politically Exposed Person") with { Categories = [new("Politically Exposed Person", null), new("Relative or Close Associate (RCA)", "Cousin")] };
        var input = new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, isRca, Flags(pep: isRca ? FlagValue.Yes : FlagValue.No))],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        Assert.Contains(expected, ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits[0].Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void the_summary_names_a_reason_code_that_is_the_stage_basis_once()
    {
        var input = new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, false, null)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = Profile("Adverse Media") }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var confirmed = Condition(ListType.AdverseMedia, stage: LegalStage.Convicted, codes: [StageVote.ReadersDisagree, StageBasis.SecondLookConfirmed]) with
        {
            LegalStageBasis = StageBasis.SecondLookConfirmed,
        };
        var text = ExplanationBuilder.Build(input, a with { Hits = [a.Hits[0] with { Conditions = [confirmed] }] }).Hits[0].Summary.ExternalData;
        Assert.Contains("判定為 ADVERSE_MEDIA（法律階段 CONVICTED（依據：第二次判讀確認（STAGE_SECOND_LOOK_CONFIRMED））；法律階段讀取者不一致（STAGE_READERS_DISAGREE））；",
            text, StringComparison.Ordinal);
    }

    [Fact]
    public void unmapped_category_with_pep_flag_no_gives_no_presumption_and_without_flags_still_does()
    {
        var unmapped = Condition(ListType.Unknown, ConditionStatus.Unknown, basis: ConditionBasis.Unmapped, codes: SourceConditions.UnmappedCategory);
        var pepNo = Condition(ListType.Pep, ConditionStatus.NotHit, basis: ConditionBasis.Flag);
        var s = Subject("VN");
        var p = Profile("Special Interest Person (SIP)", citizenship: "VN");
        Assert.DoesNotContain(DispositionPolicy.ForeignPepPresumption, DispositionPolicy.Recommend(s, p, [unmapped, pepNo], Identity(), false, TestDates.AsOf).ReasonCodes);
        Assert.Equal(Recommendation.OnList, DispositionPolicy.Recommend(s, p, [unmapped], Identity(), false, TestDates.AsOf).Recommendation);
    }

    [Fact]
    public void article_22_2_gives_no_recommendation_while_an_unknown_sanction_remains()
    {
        var unrelated = Condition(ListType.AdverseMedia, relevance: AmlRelevance.Unrelated);
        var unknown = DispositionPolicy.Recommend(Subject(), Profile("Sanctions Lists"), [unrelated, Condition(ListType.Sanction, ConditionStatus.Unknown)], Identity(), false, TestDates.AsOf);
        Assert.Null(unknown.Recommendation);
        Assert.Equal([DispositionPolicy.AdverseUnrelated, DispositionPolicy.NotDetermined], unknown.ReasonCodes);

        var notHit = DispositionPolicy.Recommend(Subject(), Profile("Sanctions Lists"), [unrelated, Condition(ListType.Sanction, ConditionStatus.NotHit)], Identity(), false, TestDates.AsOf);
        Assert.Equal(Recommendation.NotOnList, notHit.Recommendation);
        Assert.Equal([DispositionPolicy.AdverseUnrelated], notHit.ReasonCodes);
    }

    [Theory]
    [InlineData("Pep", false, false, "Person", "EMPLOYMENT_RELEVANCE,IDENTITY_CHECK")]
    [InlineData("Pep", true, false, "Person", "EMPLOYMENT_RELEVANCE")]
    [InlineData("Pep,Rca", false, false, "Person", "EMPLOYMENT_RELEVANCE")]
    [InlineData("Pep,AdverseMedia", false, false, "Person", "EMPLOYMENT_RELEVANCE,REGION_RELEVANCE,IDENTITY_CHECK,JUDGMENT_PARTY_IDENTITY")]
    [InlineData("AdverseMedia", false, false, "Entity", "REGION_RELEVANCE")]
    [InlineData("Sanction", false, true, "Person", "JUDGMENT_PARTY_IDENTITY")]
    [InlineData("Sanction", false, false, "Person", "")]
    public void pending_checks_table(string types, bool dob, bool news, string recordType, string expected)
    {
        var profile = Profile("Politically Exposed Person") with { DatesOfBirth = dob ? [new PartialDate(1980, 5, 20)] : [], RecordType = recordType };
        var conditions = types.Split(',').Select(t => Condition(Enum.Parse<ListType>(t))).ToList();
        Assert.Equal(expected, string.Join(",", DispositionPolicy.Recommend(Subject(), profile, conditions, Identity(), news, TestDates.AsOf).PendingChecks));
    }

    [Fact]
    public void not_hit_pep_beside_a_closed_adverse_media_pair_stays_no_hit()
    {
        var pair = AssessmentPolicy.Assess([Condition(ListType.Pep, ConditionStatus.NotHit), Condition(ListType.AdverseMedia)], Identity(IdentityDecision.NoMatch));
        Assert.Equal((ScreeningAssessment.NoHit, (ReviewPriority?)null), (pair.Result, pair.Priority));
        Assert.Empty(pair.ReasonCodes);
    }

    [Fact]
    public void not_hit_sanction_does_not_raise_priority()
    {
        var pair = AssessmentPolicy.Assess([Condition(ListType.Sanction, ConditionStatus.NotHit), Condition(ListType.AdverseMedia)], Identity());
        Assert.Equal((ScreeningAssessment.Review, ReviewPriority.Low), (pair.Result, pair.Priority));
    }

    [Fact]
    public void inactive_pep_is_former_with_an_influence_check_and_still_hit()
    {
        var hit = Analyze(Profile("Politically Exposed Person", "Inactive PEP"));
        var pep = Assert.Single(hit.Conditions);
        Assert.Equal((ConditionStatus.Hit, "FORMER_PEP"), (pep.Status, pep.PepType));
        Assert.Contains(DispositionPolicy.FormerPepInfluence, hit.Disposition.PendingChecks);
    }

    [Fact]
    public void the_rca_of_a_former_pep_gets_the_check()
    {
        var rca = Analyze(Profile("Relative or Close Associate (RCA)", "Spouse of Former PEP"));
        Assert.Equal("PEP_FAMILY", Assert.Single(rca.Conditions).PepType);
        Assert.Contains(DispositionPolicy.FormerPepInfluence, rca.Disposition.PendingChecks);

        Assert.DoesNotContain(DispositionPolicy.FormerPepInfluence, Analyze(Profile("Politically Exposed Person")).Disposition.PendingChecks);
    }

    [Theory]
    [InlineData(2026, null, null, false)]
    [InlineData(2026, 10, null, true)]
    [InlineData(2026, 11, 3, true)]
    [InlineData(2026, 11, 4, false)]
    public void a_role_has_ended_only_when_its_end_date_lies_before_the_analysis_date(int year, int? month, int? day, bool former) =>
        Assert.Equal(former, PepScope.IsFormerPep(
            Profile("Politically Exposed Person", roles: [new ProfileRole("部長", "某部", new PartialDate(2010), new PartialDate(year, month, day))]),
            ownRoles: true, new DateOnly(2026, 11, 4)));

    [Fact]
    public void the_analysis_takes_its_date_from_the_caller_not_the_machine_clock()
    {
        var profile = Profile("Politically Exposed Person", roles: [new ProfileRole("部長", "某部", new PartialDate(2010), new PartialDate(2026, 6, 30))]);
        var before = Analyze(profile, asOf: new DateOnly(2026, 6, 30));
        var after = Analyze(profile, asOf: new DateOnly(2026, 7, 1));
        Assert.Equal((null, "FORMER_PEP"), (Assert.Single(before.Conditions).PepType, Assert.Single(after.Conditions).PepType));
        Assert.DoesNotContain(DispositionPolicy.FormerPepInfluence, before.Disposition.PendingChecks);
        Assert.Contains(DispositionPolicy.FormerPepInfluence, after.Disposition.PendingChecks);
    }

    [Fact]
    public void a_pep_with_one_ended_and_one_current_role_is_not_former()
    {
        var asOf = new DateOnly(2026, 11, 4);
        bool Former(params PartialDate?[] ends) => PepScope.IsFormerPep(
            Profile("Politically Exposed Person", roles: ends.Select(to => new ProfileRole("部長", "某部", new PartialDate(2010), to)).ToList()), ownRoles: true, asOf);

        Assert.False(Former(new PartialDate(2014), null));
        Assert.False(Former(new PartialDate(2014), new PartialDate(2030)));
        Assert.True(Former(new PartialDate(2014), new PartialDate(2018)));
    }

    [Theory]
    [InlineData("Cousin", true)]
    [InlineData("堂兄弟", true)]
    [InlineData("叔叔", true)]
    [InlineData("姑媽", true)]
    [InlineData("舅母", true)]
    [InlineData("表姨", true)]
    [InlineData("表哥", true)]
    [InlineData("小叔, 表舅", true)]
    [InlineData("大舅媽", true)]
    [InlineData("大姑丈", true)]
    [InlineData("小叔", false)]
    [InlineData("大舅子", false)]
    [InlineData("小姨子", false)]
    public void a_relation_outside_the_statutory_family_is_flagged_and_still_hit(string sub, bool outside)
    {
        var rca = Assert.Single(Analyze(Profile("Relative or Close Associate (RCA)", sub)).Conditions);
        Assert.Equal(ConditionStatus.Hit, rca.Status);
        Assert.NotEqual("PEP_FAMILY", rca.PepType);
        Assert.Equal(outside, rca.ReasonCodes.Contains(SourceConditions.RcaOutsideStatutoryScope));
    }

    [Fact]
    public void An_active_wanted_list_entry_does_not_confirm_a_sanction_measure()
    {
        var wanted = SourceConditions.Determine(Profile("Sanctions Lists", list: new OfficialListEntry("MJIB", "Wanted List", "Active", null)), false, null, TestDates.AsOf)
            .Single(c => c.Type == ListType.Sanction);
        Assert.Equal(ConditionStatus.Unknown, wanted.Status);
        Assert.Contains(SourceConditions.SanctionMeasureNotConfirmed, wanted.ReasonCodes);
    }

    [Fact]
    public void An_unmapped_nationality_keeps_the_foreign_pep_presumption_off()
    {
        var pep = Condition(ListType.Pep);
        var profile = Profile("Politically Exposed Person", citizenship: "VN");
        Assert.Equal(Recommendation.OnList, DispositionPolicy.Recommend(Subject("VN"), profile, [pep], Identity(), false, TestDates.AsOf).Recommendation);
        var ambiguous = DispositionPolicy.Recommend(Subject("VN") with { Findings = ["AMBIGUOUS:國籍 2"] }, profile, [pep], Identity(), false, TestDates.AsOf);
        Assert.DoesNotContain(DispositionPolicy.ForeignPepPresumption, ambiguous.ReasonCodes);
    }
}
