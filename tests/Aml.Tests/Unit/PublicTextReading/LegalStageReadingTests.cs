using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Rules;
using static Aml.Tests.RulingTexts;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The legal stage read from a news text or a ruling for one Profile name (watchlist-and-adverse-information.md#stage-from-attached-news):
/// a person other than the first named, and the ruling readers in their order. The stage as the news condition carries it is tested in Cases.
/// </summary>
[Unit(typeof(LegalStageReading), typeof(RulingReading))]
public class LegalStageReadingTests
{
    // A Profile person other than 張文華 in a text that names several.
    [Theory]
    [InlineData("檢方偵結，張文華、李小四依法提起公訴，王大同則為緩起訴處分。緩起訴部分：王大同緩起訴期間為二年。", "王大同", LegalStage.Dismissed)]
    [InlineData("張文華、李小四、王大同分別加入該集團（按李小四、王大同參與犯罪組織部分，業經另案起訴）。", "李小四", LegalStage.Indicted)]
    [InlineData(CodedJudgment + "A03犯三人以上共同詐欺取財罪，處有期徒刑一年。\nA07無罪。" + CodedFacts, "王大同", LegalStage.Unknown)] // the defence lawyer is no defendant
    [InlineData(CodedHeader + "A03與A12共同犯詐欺罪，處有期徒刑一年。李小四無罪。", "李小四", LegalStage.Acquitted)] // a real name in the order
    [InlineData(CounselOnTwoLines, "王大同", LegalStage.Unknown)] // the counsel's second line
    public void legal_stage_from_news_of(string news, string name, LegalStage expected)
    {
        var reading = LegalStageReading.FromNews(news, [name]);
        Assert.Equal(expected, reading.Stage);
        Assert.Equal(reading.Stage == LegalStage.Unknown, reading.Basis is null);
    }

    private const string ListedAppellant = "上訴人即被告 張文華\n主文\n上訴駁回。\n理由\n略。";
    private const string OnlyDefendantAppealed = "被告張文華殺人案件，經地方法院判決後，被告提起上訴，本院114年度上訴字第9號於今日宣示判決。\n壹、本院主文：\n上訴駁回。\n貳、事實摘要：\n略。";
    private const string AppealOfTheirPart = "本院審理114年度上訴字第9號被告李小四等人銀行法案件於今日宣判。\n壹、判決主文：\n原判決關於李小四之宣告刑部分撤銷。\n其他上訴（即被告王大同、張文華部分）駁回。\n貳、原審判決說明：\n被告均以量刑過重為由提起上訴。";
    private const string TriedInAnotherCase = "壹、主文要旨\n李小四犯詐欺取財罪，處有期徒刑2年。\n貳、事實摘要\n李小四指派張文華（由本院另案審理）、王大同竊錄。";
    private const string ProsecutorAppealed = "上訴人 臺灣臺北地方檢察署檢察官\n被告 張文華\n主文\n上訴駁回。\n理由\n略。";
    private const string CodedJudgment = "臺灣臺北地方法院刑事判決\n公 訴 人 臺灣臺北地方檢察署檢察官\n被 告 張文華\n      李小四\n選任辯護人 王大同律師\n上列被告因詐欺等案件，經檢察官提起公訴，本院判決如下：\n主 文\n";
    private const string CodedHeader = "被 告 張文華\n      李小四\n選任辯護人 王大同律師\n上列被告因詐欺案件，本院判決如下：\n主 文\n";
    private const string CounselOnTwoLines = "被 告 張文華\n義務辯護人 林美玲\n      王大同\n上列被告因詐欺案件，本院判決如下：\n主 文\nA03犯詐欺罪，處有期徒刑一年。\nA07無罪。\n事 實\nx";
    private const string CodedFacts = "\n事 實\n一、A03與A07及真實姓名年籍不詳之人共同詐欺，A12（另行審結）提供帳戶。";

    private const string SentencedAndProceedsTaken = "本院114年度訴字第1號被告張文華詐欺案件，於今日宣判。\n壹、判決主文：\n張文華犯詐欺取財罪，處有期徒刑1年。\n張文華犯罪所得新臺幣2萬元沒收。\n貳、理由摘要：\n略。";
    private const string SentenceOnlyInReasons = "被告 張文華\n上列被告因詐欺案件，本院判決如下：\n主 文\n上訴駁回。\n理 由\n張文華犯詐欺取財罪，處有期徒刑一年，原審量刑並無不當。";
    private const string AcquittedThenSentenced = "被告 張文華\n上列被告因詐欺案件，本院判決如下：\n主 文\n張文華被訴竊盜部分無罪。\n張文華犯詐欺取財罪，處有期徒刑一年。\n理 由\n略。";
    private const string JudgmentTakesProceeds = "被告 張文華\n上列被告因詐欺案件，本院判決如下：\n主 文\n張文華犯罪所得新臺幣2萬元沒收。\n理 由\n略。";
    private const string ReleaseOpening = "本院114年度訴字第1號被告張文華詐欺案件，於今日宣判。\n壹、判決主文：\n";
    private const string ProceedsReturned = ReleaseOpening + "張文華犯罪所得新臺幣2萬元已發還被害人，不予沒收。\n貳、理由摘要：\n略。";
    private const string ObjectConfiscated = ReleaseOpening + "張文華之手機1支沒收。\n貳、理由摘要：\n略。";
    private const string RowsOpening = "本院114年度訴字第1號被告李小四等24人案件，於今日宣判。\n壹、判決主文：\n";
    private const string RowsFacts = "\n貳、犯罪事實摘要：\n李小四（編號1）、張文華（編號3）共同吸收成員。";
    private const string RowOnlyInRequest = RowsOpening + "㈠李小四等15人各犯發展組織罪，各處有期徒刑7年（編號1）。" + RowsFacts + "檢察官就其餘被告求處有期徒刑5年（編號2至3）。";
    private const string RowInAcquittingSentence = RowsOpening + "㈠李小四處有期徒刑7年（編號1），其餘被告無罪（編號2至3）。" + RowsFacts;
    private const string RowAtRangeEdges = RowsOpening + "㈠李小四等15人各犯發展組織罪，各處有期徒刑7年（編號3）、5年（編號4至5）。" + RowsFacts;

    // The ruling readers in their order (watchlist-and-adverse-information.md#stage-from-attached-news): the first that speaks
    // gives the stage and its code; an appeal dismissed, or a person tried elsewhere, gives none.
    [Theory]
    [InlineData(OrderedJudgment, LegalStage.Convicted, StageBasis.OrderUnderHeading)]
    [InlineData(OutsideTheHeading, LegalStage.Convicted, StageBasis.ReleaseWholeText)]
    [InlineData(ListedAppellant, null, null)]
    [InlineData(OnlyDefendantAppealed, null, null)]
    [InlineData(AppealOfTheirPart, null, null)]
    [InlineData(ProceedsTaken, LegalStage.Convicted, StageBasis.ProceedsConfiscated)]
    [InlineData(SentencedByNumber, LegalStage.Convicted, StageBasis.SentencedByRowNumber)]
    [InlineData(TriedInAnotherCase, null, null)]
    [InlineData(ProsecutorAppealed, null, null)]
    [InlineData(SentencedAndProceedsTaken, LegalStage.Convicted, StageBasis.OrderUnderHeading)]
    [InlineData(SentenceOnlyInReasons, null, null)] // a judgment is read in its order only
    [InlineData(AcquittedThenSentenced, LegalStage.Convicted, StageBasis.OrderUnderHeading)] // a sentence after an acquittal still convicts
    [InlineData(JudgmentTakesProceeds, null, null)] // proceeds count only in a release
    [InlineData(ProceedsReturned, null, null)]
    [InlineData(ObjectConfiscated, null, null)] // not their proceeds
    [InlineData(RowOnlyInRequest, null, null)] // the numbered sentence is outside the order
    [InlineData(RowInAcquittingSentence, null, null)]
    [InlineData(RowAtRangeEdges, LegalStage.Convicted, StageBasis.SentencedByRowNumber)] // the number is a row's low and high end
    public void ruling_reading_takes_the_first_reader_that_speaks(string news, LegalStage? expectedStage, string? expectedBasis)
    {
        string[] names = ["張文華"];
        var reading = RulingReading.Read(news, names);
        Assert.Equal((expectedStage, expectedBasis), (reading.Stage, reading.Basis));
        var stage = LegalStageReading.FromNews(news, names);
        Assert.Equal(stage.Stage == LegalStage.Unknown, stage.Basis is null);
    }
}
