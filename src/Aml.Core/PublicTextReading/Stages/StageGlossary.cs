namespace Aml.Core.PublicTextReading.Stages;

/// <summary>
/// The words and limits of the stage readers and the news digest. Each word list is plain words separated by |, no regex
/// syntax; <see cref="StagePatterns"/> composes its patterns from them.
/// </summary>
internal static class StageGlossary
{
    /// <summary>Change it with any entry.</summary>
    internal const string Version = "stage-glossary-6";

    /// <summary>Read before an indictment, so 不起訴 is never INDICTED.</summary>
    internal const string DismissalWords = "不起訴|緩起訴|撤回起訴|撤回公訴|不予起訴|免予起訴";

    internal const string NotProsecutedBefore = "不|不予|未|未經";

    internal const string NotIndictedBefore = "不|緩|撤回|予";

    internal const string IndictmentNouns = "罪名|法條";

    /// <summary>A word that may also stand for a request or a penalty range would read those as convictions.</summary>
    internal const string ConvictionWords = "判處|判刑|判決有罪|有罪確定";

    /// <summary>No word may begin another: some patterns use the list in another order.</summary>
    internal const string Penalties = "有期徒刑|無期徒刑|死刑|拘役|罰金";

    internal const string CombinedPenalties = "有期徒刑|拘役|罰金";

    internal const string TermUnits = "年|個月|月";

    /// <summary>A verb of claiming (堅稱) added here would read a claim of innocence as ACQUITTED.</summary>
    internal const string AcquittalRulingVerbs = "判決|改判|宣判|獲判";

    internal const string NotAcquittalAfter = "推定|判決";

    internal const string Settled = "定讞|確定";

    internal const string Acquitted = "無罪";

    internal const string ConfiscationWords = "沒收|追徵";

    internal static readonly string[] Confiscation = ConfiscationWords.Split('|');

    internal const string ProceedsAfterNameWords = "犯罪所得|之犯罪所得";

    internal static readonly string[] ProceedsAfterName = ProceedsAfterNameWords.Split('|');

    internal const string TriedElsewhereNotes = "審理中|另案審理";

    /// <summary>With no stage read, these make the person ALLEGED.</summary>
    internal const string InvestigationWords = "偵辦|調查";

    internal static readonly string[] Investigation = InvestigationWords.Split('|');

    internal const string SuspicionWords = "涉|嫌|偵辦|調查|逮捕|拘提|約談|羈押|收押|移送|函送|交保|搜索|查獲|到案|被告|共犯|首腦|主謀|成員|車手|起訴|通緝";

    internal const string GroupCounters = "人|名|嫌|被告";

    internal const string NotTheirProceedsWords = "參與人|第三人|無罪|不予沒收|不另為沒收|已發還|駁回|聲請";

    internal const string NotThisOrderWords = "無罪|原審|第一審|上訴|前經";

    internal const string NegationWords = "未|沒有|沒|不會|無|是否";

    internal static readonly string[] Negations = NegationWords.Split('|');

    /// <summary>The first that ends the text before the keyword is taken, so a longer word stands first (遭到 before 遭).</summary>
    internal const string PassiveWords = "遭到|遭|被|受";

    internal static readonly string[] Passives = PassiveWords.Split('|');

    /// <summary>聲請法院, 提請法院 and the like ask for a step or pass the case on, so they are not counted.</summary>
    internal static readonly (string Modal, string NotBefore, string NotAfter)[] CourtRequests = [("建請", "", ""), ("請法院", "聲申提呈報函移", "")];

    /// <summary>NotBefore / NotAfter skip words that only hold its characters (許可, 恐嚇). ponytail: a name holding 可 still reads as a modal: the safe side.</summary>
    internal static readonly (string Modal, string NotBefore, string NotAfter)[] Modals =
    [
        ("可", "許認核", "疑是"), ("恐", "", "嚇怖慌懼龍"), ("求", "要訴需追", "償援助職"), ("最重", "", ""), ("推定", "", ""),
        ("擬", "模虛", ""), ("預計", "", ""), ("即將", "", ""), ("將會", "", ""), ("若", "", "干"), ("如果", "", ""), ("一旦", "", ""), ("據傳", "", ""),
        .. CourtRequests,
    ];

    /// <summary>The only defendant's names carry it: a one-defendant order may say 被告無罪 without the name.</summary>
    internal const string Defendant = "被告";

    /// <summary>ponytail: a person with a rarer surname is not told apart.</summary>
    internal const string CommonSurnames =
        "陳林黃張李王吳劉蔡楊許鄭謝郭洪曾邱廖賴周徐蘇葉莊呂江何蕭羅高潘簡朱鍾鐘游彭詹胡施沈余盧梁趙顏柯翁魏孫戴范方宋鄧杜傅侯曹薛丁卓阮馬董溫唐藍蔣石古紀姚連馮歐程湯田康姜白汪鄒尤巫黎涂龔嚴韓袁金童陸夏柳邵錢伍倪于譚駱熊任甘秦顧毛章史官萬俞雷粘饒";

    /// <summary>ponytail: the relation must follow 的 or 之.</summary>
    internal const string RelationWords = "丈夫|先生|太太|老公|老婆|配偶|前妻|前夫|前女友|前男友|男友|友人|助理|秘書|司機|特助|部屬|下屬|員工|同事|合夥人|律師";

    /// <summary>A longer word stands before the word it begins with (上訴人即 before 上訴人).</summary>
    internal const string DefendantLinePrefixes = "上訴人即|上訴人|聲請人即|抗告人即|即";

    /// <summary>A kind left out lets the counsel's names run on as defendants.</summary>
    internal const string CounselKinds = "選任|指定|公設|義務|共同選任|共同指定";

    internal const string AgentKinds = "訴訟|法定|告訴";

    internal const string OtherPartyHeads = "上列|輔佐人";

    /// <summary>A role that is the defendant's own would cut their block short.</summary>
    internal const string OtherPartyRoles = "公訴人|上訴人|告訴人|參與人|被害人|具保人|聲請人|受刑人|抗告人|檢察官";

    /// <summary>A word that may begin a name would drop that defendant.</summary>
    internal const string OpeningGoesOnWords = "提起|不服|上訴";

    internal static readonly string[] OpeningGoesOn = OpeningGoesOnWords.Split('|');

    internal const string NamedAsDefendant = "下稱被告";

    internal const string ListGoesOnWords = "等|、|及|與";

    internal static readonly string[] ListGoesOn = ListGoesOnWords.Split('|');

    /// <summary>From such a clause to the next naming the person, in its sentence, the stage keywords are not theirs.</summary>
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

    internal const int MaxNames = 100;

    internal const int MaxOpeningDefendants = 100;

    /// <summary>An order with no 事實 / 理由 heading is read for this many lines; also the lines looked at for a release's heading.</summary>
    internal const int MaxOrderLines = 40;

    internal const int MaxReleaseLines = 400;

    internal const int MaxOpeningLines = 8;
}
