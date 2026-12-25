namespace Aml.Core.PublicTextReading.Sentences;

internal static class SentenceWords
{
    internal const string NegationWords = "未|沒有|沒|不會|無|是否";

    internal static readonly string[] Negations = NegationWords.Split('|');

    internal const string PassiveWords = "遭到|遭|被|受";

    internal static readonly string[] Passives = PassiveWords.Split('|');

    internal static readonly (string Modal, string NotBefore, string NotAfter)[] CourtRequests = [("建請", "", ""), ("請法院", "聲申提呈報函移", "")];

    internal static readonly (string Modal, string NotBefore, string NotAfter)[] Modals =
    [
        ("可", "許認核", "疑是"), ("恐", "", "嚇怖慌懼龍"), ("求", "要訴需追", "償援助職"), ("最重", "", ""), ("推定", "", ""),
        ("擬", "模虛", ""), ("預計", "", ""), ("即將", "", ""), ("將會", "", ""), ("若", "", "干"), ("如果", "", ""), ("一旦", "", ""), ("據傳", "", ""),
        .. CourtRequests,
    ];

    internal const string RelationWords = "丈夫|先生|太太|老公|老婆|配偶|前妻|前夫|前女友|前男友|男友|友人|助理|秘書|司機|特助|部屬|下屬|員工|同事|合夥人|律師";

    internal const int MaxNames = 100;
}
