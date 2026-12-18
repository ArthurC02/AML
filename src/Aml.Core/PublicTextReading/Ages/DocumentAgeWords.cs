namespace Aml.Core.PublicTextReading.Ages;

/// <summary>Known incomplete; each list makes the hint rarer, except <see cref="Qualifying"/> (identity-adjudication.md#implausible-age-at-a-dated-document-advisory).</summary>
internal static class DocumentAgeWords
{
    /// <summary>Longest first; 實際負責人 and 常務董事 end in one.</summary>
    public static readonly string[] Qualifying =
        ["實際負責人", "共同被告", "副董事長", "副總經理", "獨立董事", "常務董事", "嫌疑人", "董事長", "總經理", "負責人", "執行長", "監察人", "被告", "嫌犯", "犯嫌", "董事"];

    public static readonly string[] NotRolePrefixes = ["代位", "原", "準"];

    public static readonly string[] Kinship = ["兒子", "女兒", "孫子", "孫女", "子女", "幼子", "幼女"];

    /// <summary>Over it the item is silent: no article names a person a thousand times.</summary>
    public const int MaxMentions = 1000;

    public static readonly string[] Disqualifying =
    [
        "主任檢察官", "被害人", "受害人", "被害者", "受害者", "告訴人", "告發人", "檢舉人", "證人", "少年", "少女", "男童", "女童", "兒童", "學童",
        "幼童", "學生", "檢察官", "審判長", "法官", "律師", "辯護人", "警員", "員警", "警官",
    ];

    /// <summary>A juvenile defendant may be the young customer.</summary>
    public static readonly string[] MinorCues =
    [
        "少年", "少女", "未成年", "兒童", "男童", "女童", "幼童", "學童", "孩童", "國小", "國中", "小學", "中學生", "學生", "高中", "國一", "國二", "國三",
        "幼稚園", "幼兒園", "就讀", "年幼", "年紀尚幼", "幼兒", "嬰兒", "稚子", "小六生",
        // a minor acting through others
        "法定代理人", "監護人", "監護宣告", "受監護", "輔助宣告", "無行為能力", "限制行為能力", "代為出席", "由父母",
        // a minor can be a civil defendant or an heir holding shares
        "民事", "原告", "繼承", "遺產", "損害賠償", "連帶給付",
    ];

    /// <summary>A minor whose name is so used is the same person.</summary>
    public static readonly string[] NominalCues = ["人頭", "掛名", "冒名", "冒用", "盜用", "借名", "名義負責人", "登記負責人"];

    public static readonly System.Buffers.SearchValues<string> SilentCues =
        System.Buffers.SearchValues.Create([.. MinorCues, .. NominalCues], StringComparison.Ordinal);

    public static readonly string[] SentenceCues = ["否認", "並非", "不是", "誤傳", "誤認", "誤植", "同名", "冒用", "冒名", "盜用", "人頭", "掛名", "名義", "被害", "受害", "遭詐", "受騙"];

    public const char NegationBeforeRole = '非';

    public const int MinorAge = 18;

    public static readonly System.Buffers.SearchValues<char> SentenceEnds = System.Buffers.SearchValues.Create(SharedKernel.TextCharacters.SentenceOrLineEnds);
}
