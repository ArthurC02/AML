using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Screening.Stage;
using Aml.Core.Subjects;

namespace Aml.Core.Screening;

/// <summary>Whether the named Profile person's conduct is unrelated to money laundering under Article 22 ②.</summary>
internal static partial class PredicateOffences
{
    // ponytail: controlled conduct lists. Only UNRELATED is extracted, and only when the source states both a conduct that
    // is no predicate offence and a jurisdiction; RELATED is left to the reviewer, as GC-02 and GC-11 keep UNCERTAIN.
    // Predicate offences follow 洗錢防制法第 3 條 (minimum sentence of six months or more, plus the listed statutes): every
    // offence word of the news digest with a risk category (one table, NewsDigests.OffenceWords), and these wider or
    // English forms the digest does not read as an offence.
    private static readonly string[] OtherPredicateConduct =
    [
        "詐取", "恐怖", "加重妨害自由", "加重剝奪", "擄人", "凌虐", "銀行法", "不實發票", "假發票", "偽造", "槍砲", "強制性交", "證券交易法", "證交法", "智慧財產", "著作權", "商標",
        "fraud", "laundering", "bribery", "corruption", "trafficking", "tax evasion", "murder", "robbery", "kidnap", "extortion",
        "theft", "firearm", "sexual assault", "securities",
    ];

    private static readonly string[] PredicateConduct =
        [.. NewsDigests.OffenceWords.Where(w => w.Category is not null).Select(w => w.Word), .. OtherPredicateConduct];

    // 刑法 185-3 II, 185-4: these consequences carry six months or more, so they are predicate offences whatever the conduct.
    private static readonly string[] SeriousConsequence = ["致死", "致人於死", "致重傷", "逃逸", "hit-and-run", "death"];

    private static readonly string[] NonPredicateConduct =
    [
        "酒駕", "酒後駕車", "交通事故", "過失傷害", "傷害罪", "妨害名譽", "誹謗", "公然侮辱", "性騷擾", "家暴",
        "drunk driving", "defamation", "traffic accident",
    ];

    /// <summary>Article 22 ② input: UNRELATED needs a jurisdiction and non-predicate conduct by the named Profile person.</summary>
    internal static AmlRelevance Relevance(IReadOnlyList<string> risks, string? news, SourceProfile p)
    {
        var hasPredicateRiskCategory = risks.Count > 0;
        if (news is null || hasPredicateRiskCategory) return AmlRelevance.Uncertain;
        var statesJurisdiction = (p.AllegationCountries ?? []).Count > 0 || Dateline().IsMatch(news);
        var offenceText = NewsDigests.WithoutInnocentCompounds(news);
        var mentionsPredicateOffence = PredicateConduct.Concat(SeriousConsequence).Any(w => offenceText.Contains(w, StringComparison.OrdinalIgnoreCase))
            || ThreatForProperty().IsMatch(offenceText);
        var personNamedInNonPredicateConduct = CjkText.Sentences(news).Where(s => StageText.MentionsAnyName(s, p.Names))
            .Any(s => NonPredicateConduct.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase)));
        return statesJurisdiction && personNamedInNonPredicateConduct && !mentionsPredicateOffence ? AmlRelevance.Unrelated : AmlRelevance.Uncertain;
    }

    /// <summary>An ADVERSE_MEDIA condition about conduct unrelated to money laundering (Article 22 ②): it is set aside.</summary>
    internal static bool IsUnrelatedAdverseMedia(SourceCondition c) => c.Type == ListType.AdverseMedia && c.AmlRelevance == AmlRelevance.Unrelated;

    // "〔記者丙／台北報導〕", "（中央社台北6日電）": the report states where it happened.
    [GeneratedRegex("／\\p{IsCJKUnifiedIdeographs}{2,4}報導|中央社\\p{IsCJKUnifiedIdeographs}{2,4}\\d{1,2}日電")]
    private static partial Regex Dateline();

    // 刑法 346: 恐嚇 with property in the same sentence (恐嚇取款, 恐嚇被害人交付財物, 以恐嚇手段取財) is extortion, a predicate offence.
    [GeneratedRegex("恐嚇[^。；！？\\n]{0,20}?(財|款|錢|得利|金|元|贖)")]
    private static partial Regex ThreatForProperty();
}
