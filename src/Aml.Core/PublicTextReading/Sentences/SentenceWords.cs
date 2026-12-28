namespace Aml.Core.PublicTextReading.Sentences;

internal static class SentenceWords
{
    internal const string NegationWords = "未|沒有|沒|不會|無|不具|不具備|欠缺|是否";

    internal static readonly string[] Negations = NegationWords.Split('|');

    internal const string PassiveWords = "遭到|遭|被|受|繼續";

    internal static readonly string[] Passives = PassiveWords.Split('|');

    internal static readonly (string Modal, string NotBefore, string NotAfter)[] Modals =
    [
        ("可", "許認核", "疑是"), ("恐", "", "嚇怖慌懼龍"), ("求", "要訴需追", "償援助職"), ("最重", "", ""), ("推定", "", ""),
        ("擬", "模虛", ""), ("預計", "", ""), ("即將", "", ""), ("將會", "", ""), ("若", "", "干"), ("如果", "", ""), ("一旦", "", ""), ("據傳", "", ""),
        ("建請", "", ""), ("請法院", "聲申提呈報函移", ""),
    ];

    internal const string RelationWords = "丈夫|先生|太太|老公|老婆|妻子|配偶|前妻|前夫|女友|男友|友人|朋友|親友|家人|父親|母親|兒子|女兒|哥哥|弟弟|姊姊|姐姐|妹妹|胞兄|胞弟|胞姊|胞妹|助理|秘書|司機|特助|部屬|下屬|員工|同事|合夥人|律師";
}
