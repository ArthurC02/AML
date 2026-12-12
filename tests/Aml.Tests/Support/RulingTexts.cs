namespace Aml.Tests;

/// <summary>Invented rulings, one for each ruling reader that gives a stage, read by the stage readers' tests and the news condition's.</summary>
public static class RulingTexts
{
    public const string OrderedJudgment = "被告 張文華\n上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：\n主 文\n張文華犯詐欺取財罪，處有期徒刑一年。\n理 由\n被告張文華坦承犯行。";
    public const string OutsideTheHeading = "本院114年度訴字第1號被告張文華等人詐欺案件，於今日宣判。\n壹、判決主文：\n李小四處有期徒刑2年。\n貳、理由摘要：\n張文華犯詐欺取財罪，處有期徒刑1年。";
    public const string ProceedsTaken = "壹、主文摘要說明：\n一、原判決關於李小四、張文華之沒收部分均撤銷。\n二、李小四犯罪所得新臺幣5萬元、張文華犯罪所得新臺幣2萬元，除應發還被害人外，沒收之。\n貳、理由\n略。";
    public const string SentencedByNumber = "本院114年度訴字第1號被告李小四等24人案件，於今日宣判。\n壹、判決主文：\n㈠李小四等15人各犯發展組織罪，各處有期徒刑7年（編號1）、5年（編號2至3）。\n㈡王大同無罪。\n貳、犯罪事實摘要：\n李小四（編號1）、張文華（編號3）共同吸收成員。";
}
