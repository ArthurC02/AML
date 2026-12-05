using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Screening.Stage;
using Aml.Core.Shared;

namespace Aml.Core.Screening;

/// <summary>
/// What the Article 22 ② relevance reads from news text, read once from the text and the Profile's names alone
/// (platform-contract.md#the-document-reading); <see cref="PredicateOffences.Relevance"/> weighs it with the Profile's risk
/// categories and allegation countries.
/// </summary>
/// <param name="DatelineStatesJurisdiction">The text has a dateline that says where it happened (〔記者丙／台北報導〕, 中央社台北6日電).</param>
/// <param name="MentionsPredicateOffence">The text mentions a predicate offence, a serious consequence, or a threat for property.</param>
/// <param name="NamedInNonPredicateConduct">A sentence naming the person mentions conduct that is no predicate offence (酒駕, defamation …).</param>
public sealed partial record AmlRelevanceStated(bool DatelineStatesJurisdiction, bool MentionsPredicateOffence, bool NamedInNonPredicateConduct)
{
    // ponytail: controlled conduct lists. Only UNRELATED is extracted, and only when the source states both a conduct that
    // is no predicate offence and a jurisdiction; RELATED is left to the reviewer, as GC-02 and GC-11 keep UNCERTAIN.
    // Predicate offences follow 洗錢防制法第 3 條 (minimum sentence of six months or more, plus the listed statutes): every
    // offence word of the news digest with a risk category (one table, NewsDigests.OffenceWords), and these wider or
    // English forms the digest does not read as an offence.
    private static readonly string[] OtherPredicateConduct =
    [
        "詐取", "恐怖", "加重妨害自由", "加重剝奪", "擄人", "凌虐", "銀行法", "不實發票", "假發票", "偽造", "槍砲", "強制性交", "強制猥褻", "重傷害", "重傷罪", "縱火", "放火", "性侵",
        "證券交易法", "證交法", "智慧財產", "著作權", "商標",
        "fraud", "laundering", "bribery", "corruption", "trafficking", "tax evasion", "murder", "robbery", "kidnap", "extortion",
        "theft", "firearm", "sexual assault", "rape", "arson", "securities",
    ];

    private static readonly string[] PredicateConduct =
        [.. NewsDigests.OffenceWords.Where(w => w.Category is not null).Select(w => w.Word), .. OtherPredicateConduct];

    // 刑法 185-3 II, 185-4: these consequences carry six months or more, so they are predicate offences whatever the conduct.
    private static readonly string[] SeriousConsequence =
        ["致死", "致人於死", "致重傷", "逃逸", "撞死", "撞斃", "輾斃", "身亡", "喪命", "hit-and-run", "death", "killed", "kills"];

    private static readonly string[] NonPredicateConduct =
    [
        "酒駕", "酒後駕車", "交通事故", "過失傷害", "傷害罪", "妨害名譽", "誹謗", "公然侮辱", "性騷擾", "家暴",
        "drunk driving", "defamation", "traffic accident",
    ];

    private static readonly Func<string, bool> MentionsPredicateWord = Matcher(PredicateConduct.Concat(SeriousConsequence));
    private static readonly Func<string, bool> MentionsNonPredicateWord = Matcher(NonPredicateConduct);

    // CJK words match anywhere. An English word starts at a word's start (skills holds no kills, Carson no arson) and may
    // run on (kidnapped, firearms); a CJK character before it counts as a start, since news writes 張文華killed too.
    private static Func<string, bool> Matcher(IEnumerable<string> words)
    {
        var all = words.ToList();
        var cjk = all.Where(w => !char.IsAsciiLetter(w[0])).ToArray();
        var english = all.Where(w => char.IsAsciiLetter(w[0])).Select(Regex.Escape).ToList();
        var regex = new Regex("(?<![A-Za-z])(?:" + string.Join("|", english) + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text => cjk.Any(w => text.Contains(w, StringComparison.Ordinal)) || (english.Count > 0 && regex.IsMatch(text));
    }

    /// <summary>The relevance facts of <paramref name="text"/> for the person written as <paramref name="names"/>.</summary>
    public static AmlRelevanceStated Read(string text, IReadOnlyList<string> names)
    {
        // The text and the names in their reading fold, so a direct caller reads as the Case does.
        text = TextFolding.ForReading(text);
        names = [.. names.Select(TextFolding.ForReading)];
        var offenceText = NewsDigests.WithoutInnocentCompounds(text);
        return new(Dateline().IsMatch(text),
            MentionsPredicateWord(offenceText) || ThreatForProperty().IsMatch(offenceText),
            CjkText.Sentences(text).Where(s => StageText.MentionsAnyName(s, names)).Any(MentionsNonPredicateWord));
    }

    // "〔記者丙／台北報導〕", "（中央社台北6日電）": the report states where it happened.
    [GeneratedRegex("／\\p{IsCJKUnifiedIdeographs}{2,4}報導|中央社\\p{IsCJKUnifiedIdeographs}{2,4}\\d{1,2}日電")]
    private static partial Regex Dateline();

    // 刑法 346: 恐嚇 with property in the same sentence (恐嚇取款, 恐嚇被害人交付財物, 以恐嚇手段取財) is extortion, a predicate offence.
    [GeneratedRegex("恐嚇[^。；！？\\n]{0,20}?(財|款|錢|得利|金|元|贖)")]
    private static partial Regex ThreatForProperty();
}
