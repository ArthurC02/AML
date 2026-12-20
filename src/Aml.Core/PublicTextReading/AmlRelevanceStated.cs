using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading;

/// <summary>Article 22 ② facts (watchlist-and-adverse-information.md#aml-relevance-of-adverse-news), weighed by <c>Cases.Conditions.PredicateOffences</c>.</summary>
public sealed partial record AmlRelevanceStated(bool DatelineStatesJurisdiction, bool MentionsPredicateOffence, bool NamedInNonPredicateConduct)
{
    // ponytail: controlled lists after 洗錢防制法第 3 條; only UNRELATED is extracted, RELATED never.
    private static readonly string[] OtherPredicateConduct =
    [
        "詐取", "恐怖", "加重妨害自由", "加重剝奪", "擄人", "凌虐", "銀行法", "不實發票", "假發票", "偽造", "槍砲", "強制性交", "強制猥褻", "重傷害", "重傷罪", "縱火", "放火", "性侵",
        "證券交易法", "證交法", "智慧財產", "著作權", "商標",
        "fraud", "laundering", "bribery", "corruption", "trafficking", "tax evasion", "murder", "robbery", "kidnap", "extortion",
        "theft", "firearm", "sexual assault", "rape", "arson", "securities",
    ];

    private static readonly string[] PredicateConduct =
        [.. OffenceWords.Table.Where(w => w.Category is not null).Select(w => w.Word), .. OtherPredicateConduct];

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

    // skills holds no kills, but kidnapped holds kidnap and 張文華killed holds killed.
    private static Func<string, bool> Matcher(IEnumerable<string> words)
    {
        var all = words.ToList();
        var cjk = all.Where(w => !char.IsAsciiLetter(w[0])).ToArray();
        var english = all.Where(w => char.IsAsciiLetter(w[0])).Select(Regex.Escape).ToList();
        var regex = new Regex("(?<![A-Za-z])(?:" + string.Join("|", english) + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return text => cjk.Any(w => text.Contains(w, StringComparison.Ordinal)) || (english.Count > 0 && regex.IsMatch(text));
    }

    public static AmlRelevanceStated Read(string text, IReadOnlyList<string> names)
    {
        text = TextFolding.ForReading(text);
        names = [.. names.Select(TextFolding.ForReading)];
        var offenceText = OffenceWords.WithoutInnocentCompounds(text);
        return new(Dateline().IsMatch(text),
            MentionsPredicateWord(offenceText) || ThreatForProperty().IsMatch(offenceText),
            CjkText.Sentences(text).Where(s => SentenceText.MentionsAnyName(s, names)).Any(MentionsNonPredicateWord));
    }

    [GeneratedRegex("／\\p{IsCJKUnifiedIdeographs}{2,4}報導|中央社\\p{IsCJKUnifiedIdeographs}{2,4}\\d{1,2}日電")]
    private static partial Regex Dateline();

    // 刑法 346: 恐嚇 with property in the same sentence is extortion, a predicate offence.
    [GeneratedRegex("恐嚇[^。；！？\\n]{0,20}?(財|款|錢|得利|金|元|贖)")]
    private static partial Regex ThreatForProperty();
}
