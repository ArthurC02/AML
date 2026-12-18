namespace Aml.Core.PublicTextReading.Sentences;

/// <summary>
/// The words that qualify a clause (negation, passive, modal, relation) and the name limit. Each word list is plain words
/// separated by |, no regex syntax; <see cref="SentencePatterns"/> composes its patterns from them.
/// </summary>
internal static class SentenceWords
{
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

    /// <summary>ponytail: the relation must follow 的 or 之.</summary>
    internal const string RelationWords = "丈夫|先生|太太|老公|老婆|配偶|前妻|前夫|前女友|前男友|男友|友人|助理|秘書|司機|特助|部屬|下屬|員工|同事|合夥人|律師";

    internal const int MaxNames = 100;
}
