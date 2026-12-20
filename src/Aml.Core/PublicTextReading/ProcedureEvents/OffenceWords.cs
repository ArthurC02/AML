using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

/// <summary>The offence words of a sentence and their risk categories; Article 22 ② reads the same table.</summary>
internal static class OffenceWords
{
    private const int MaxOffences = 5;

    // A shorter word inside a longer one found (吸金 in 違法吸金) is not counted again.
    public static List<(string Word, string? Category)> Read(string sentence)
    {
        sentence = WithoutInnocentCompounds(sentence);
        var covered = new bool[sentence.Length];
        // Every word covers its places in the table's order, before the found ones are ordered by place.
        return Table.Select(w => (At: Cover(sentence, w.Word, covered), w.Word, w.Category)).Where(f => f.At >= 0)
            .DistinctBy(f => f.Word, StringComparer.Ordinal).OrderBy(f => f.At).Take(MaxOffences).Select(f => (f.Word, f.Category)).ToList();
    }

    private static int Cover(string sentence, string word, bool[] covered)
    {
        var first = -1;
        for (var at = sentence.IndexOf(word, StringComparison.Ordinal); at >= 0; at = sentence.IndexOf(word, at + word.Length, StringComparison.Ordinal))
            first = Claim(covered, at, word.Length) && first < 0 ? at : first;
        return first;
    }

    // A place already covered by a longer word is not claimed again.
    private static bool Claim(bool[] covered, int at, int length)
    {
        var place = covered.AsSpan(at, length);
        if (place.Contains(true)) return false;
        place.Fill(true);
        return true;
    }

    // Blanked, same length, before the table's words match, so places in the text stay where they were.
    private static readonly (string Phrase, string Blank)[] InnocentCompounds =
        [.. new[] { "企圖利用", "意圖利用", "自行車手", "賽車手", "情緒勒索", "道德綁架" }.Select(p => (p, TextSpacing.Blank(p.Length)))];

    // Replace returns the same string where the phrase is absent.
    internal static string WithoutInnocentCompounds(string text)
    {
        foreach (var (phrase, blank) in InnocentCompounds) text = text.Replace(phrase, blank, StringComparison.Ordinal);
        return text;
    }

    // FATF categories and 洗錢防制法第 3 條 predicates; null: no predicate by itself.
    internal static readonly (string Word, string? Category)[] Table = new (string, string?)[]
    {
        ("違反證券交易法", "MARKET_ABUSE"), ("違反期貨交易法", "MARKET_ABUSE"), ("操縱股價", "MARKET_ABUSE"), ("內線交易", "MARKET_ABUSE"), ("炒股", "MARKET_ABUSE"),
        ("違反洗錢防制法", "MONEY_LAUNDERING"), ("洗錢", "MONEY_LAUNDERING"),
        ("詐欺", "FRAUD"), ("詐騙", "FRAUD"), ("詐貸", "FRAUD"), ("車手", "FRAUD"), ("人頭帳戶", "FRAUD"),
        ("違反銀行法", "FINANCIAL_CRIME"), ("地下匯兌", "FINANCIAL_CRIME"), ("地下通匯", "FINANCIAL_CRIME"), ("違法吸金", "FINANCIAL_CRIME"), ("吸金", "FINANCIAL_CRIME"),
        ("違反稅捐稽徵法", "TAX_EVASION"), ("逃漏稅", "TAX_EVASION"), ("逃稅", "TAX_EVASION"),
        ("違反商業會計法", "FORGERY"), ("偽造有價證券", "FORGERY"), ("偽造文書", "FORGERY"),
        ("偽造貨幣", "COUNTERFEITING"), ("偽鈔", "COUNTERFEITING"), ("仿冒", "COUNTERFEITING"), ("盜版", "COUNTERFEITING"), ("侵害商標", "COUNTERFEITING"),
        ("違反著作權法", "COUNTERFEITING"),
        ("背信", "BREACH_OF_TRUST"), ("侵占", "BREACH_OF_TRUST"), ("掏空", "BREACH_OF_TRUST"),
        ("貪污", "CORRUPTION"), ("貪汙", "CORRUPTION"), ("圖利", "CORRUPTION"), ("收賄", "BRIBERY"), ("受賄", "BRIBERY"), ("行賄", "BRIBERY"), ("賄賂", "BRIBERY"),
        ("販毒", "DRUG_TRAFFICKING"), ("運毒", "DRUG_TRAFFICKING"), ("毒品", "DRUG_TRAFFICKING"),
        ("走私", "SMUGGLING"), ("人口販運", "HUMAN_TRAFFICKING"), ("偷渡", "HUMAN_TRAFFICKING"), ("組織犯罪", "ORGANISED_CRIME"),
        ("資恐", "TERRORISM"), ("恐怖攻擊", "TERRORISM"), ("恐怖組織", "TERRORISM"),
        ("違反槍砲", "ARMS_TRAFFICKING"), ("槍械", "ARMS_TRAFFICKING"),
        ("擄人勒贖", "VIOLENT_CRIME"), ("綁架", "VIOLENT_CRIME"), ("殺人", "VIOLENT_CRIME"), ("強盜", "VIOLENT_CRIME"),
        ("竊盜", "THEFT"), ("搶奪", "THEFT"), ("贓物", "THEFT"), ("恐嚇取財", "EXTORTION"), ("恐嚇得利", "EXTORTION"), ("勒索", "EXTORTION"),
        ("妨害性自主", "SEXUAL_OFFENCE"), ("性剝削", "SEXUAL_OFFENCE"),
        ("盜採", "ENVIRONMENTAL_CRIME"), ("非法傾倒", "ENVIRONMENTAL_CRIME"), ("違反公司法", "CORPORATE_CRIME"),
        ("公共危險", null), ("賭博", null), ("傷害", null), ("恐嚇", null), ("妨害自由", null),
    }.OrderByDescending(w => w.Item1.Length).ToArray();
}
