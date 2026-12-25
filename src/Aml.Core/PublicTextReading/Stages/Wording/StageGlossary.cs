namespace Aml.Core.PublicTextReading.Stages.Wording;

internal static class StageGlossary
{
    internal const string DismissalWords = "不起訴|緩起訴|撤回起訴|撤回公訴|不予起訴|免予起訴";

    internal const string NotProsecutedBefore = "不|不予|未|未經";

    internal const string NotIndictedBefore = "不|緩|撤回|予";

    internal const string IndictmentNouns = "罪名|法條";

    internal const string ConvictionWords = "判處|判刑|判決有罪|有罪確定";

    internal const string Penalties = "有期徒刑|無期徒刑|死刑|拘役|罰金";

    internal const string CombinedPenalties = "有期徒刑|拘役|罰金";

    internal const string TermUnits = "年|個月|月";

    internal const string AcquittalRulingVerbs = "判決|改判|宣判|獲判";

    internal const string NotAcquittalAfter = "推定|判決";

    internal const string Settled = "定讞|確定";

    internal const string Acquitted = "無罪";

    internal const string ConfiscationWords = "沒收|追徵";

    internal static readonly string[] Confiscation = ConfiscationWords.Split('|');

    internal const string ProceedsAfterNameWords = "犯罪所得|之犯罪所得";

    internal static readonly string[] ProceedsAfterName = ProceedsAfterNameWords.Split('|');

    internal const string TriedElsewhereNotes = "審理中|另案審理";

    internal const string InvestigationWords = "偵辦|調查";

    internal static readonly string[] Investigation = InvestigationWords.Split('|');

    internal const string SuspicionWords = "涉|嫌|偵辦|調查|逮捕|拘提|約談|羈押|收押|移送|函送|交保|搜索|查獲|到案|被告|共犯|首腦|主謀|成員|車手|起訴|通緝";

    internal const string GroupCounters = "人|名|嫌|被告";

    internal const string NotTheirProceedsWords = "參與人|第三人|無罪|不予沒收|不另為沒收|已發還|駁回|聲請";

    internal const string NotThisOrderWords = "無罪|原審|第一審|上訴|前經";

    internal const string Defendant = "被告";

    internal const string DefendantLinePrefixes = "上訴人即|上訴人|聲請人即|抗告人即|即";

    internal const string CounselKinds = "選任|指定|公設|義務|共同選任|共同指定";

    internal const string AgentKinds = "訴訟|法定|告訴";

    internal const string OtherPartyHeads = "上列|輔佐人";

    internal const string OtherPartyRoles = "公訴人|上訴人|告訴人|參與人|被害人|具保人|聲請人|受刑人|抗告人|檢察官";

    internal const string OpeningGoesOnWords = "提起|不服|上訴";

    internal static readonly string[] OpeningGoesOn = OpeningGoesOnWords.Split('|');

    internal const string NamedAsDefendant = "下稱被告";

    internal const string ListGoesOnWords = "等|、|及|與";

    internal static readonly string[] ListGoesOn = ListGoesOnWords.Split('|');

    internal const string OtherPersonOpenerWords = "同案";

    internal static readonly string[] OtherPersonOpeners = OtherPersonOpenerWords.Split('|');

    internal const string CourtBenches = "本院|合議庭|國民法官法庭";

    internal const string OrderRulingVerbs = "判決|改判";

    internal const string OrderHeadingWord = "主文";

    internal const string OrderHeadingQualifiers = "要旨|摘要";

    internal const string Pronounced = "宣判";

    internal const string ReleaseRuledWords = "宣判|判決";

    internal const string CourtRegions = "臺灣|福建";

    internal const string OrderEndHeadings = "事實|理由";

    internal const int MaxOpeningDefendants = 100;

    internal const int MaxOrderLines = 40;

    internal const int MaxReleaseLines = 400;

    internal const int MaxOpeningLines = 8;
}
