using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// A screened subject and a candidate Profile, prepared once for the rules that compare them: the dates kept that are real
/// dates on or before the analysis date (<see cref="RealDates"/>), the texts read (<see cref="PairTexts"/>), the national
/// IDs compared (<see cref="HardConflictGate.CompareNationalIds"/>), and the findings that preparation gave, in its order.
/// </summary>
internal sealed class CandidatePair
{
    private CandidatePair(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<NewsItem> news, DateOnly? asOf, PairTexts texts,
        HardConflictGate.NationalIds ids, DirectNameBirthMatch.SuppliedBirth supplied, List<string> findings) =>
        (Subject, Profile, News, AsOf, Texts, Ids, Supplied, Findings) = (subject, profile, news, asOf, texts, ids, supplied, findings);

    /// <summary>The subject, its dates kept.</summary>
    internal ScreenedSubject Subject { get; }

    /// <summary>The Profile, its dates kept.</summary>
    internal SourceProfile Profile { get; }

    /// <summary>The news attached to the Profile, their publication dates kept.</summary>
    internal IReadOnlyList<NewsItem> News { get; }

    /// <summary>The analysis date; null where no future bound applies.</summary>
    internal DateOnly? AsOf { get; }

    internal PairTexts Texts { get; }

    internal HardConflictGate.NationalIds Ids { get; }

    /// <summary>The birth dates as supplied, before any was dropped.</summary>
    internal DirectNameBirthMatch.SuppliedBirth Supplied { get; }

    /// <summary>The pair's findings: the dates dropped, a suspect death chronology, the notes or stated birth dates not read;
    /// the rules that read the pair add theirs.</summary>
    internal List<string> Findings { get; }

    /// <summary>
    /// The pair from each attached item's stated reading (<see cref="NewsStated"/>, one per item in the order of
    /// <paramref name="news"/>, read elsewhere or by <see cref="PairTexts.ReadNews"/>): the dates kept, then a suspect death
    /// chronology noted, then the notes read and the stated birth dates kept, then the national IDs compared.
    /// </summary>
    internal static CandidatePair Of(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, DateOnly? asOf)
    {
        var real = RealDates.Keep(s, p, news, asOf);
        var findings = real.Findings.ToList();
        if (HardConflictGate.SuspectDeathChronology(real.Profile)) findings.Add($"{Shared.Findings.FieldConflict}:{Shared.Findings.DateOfDeathField}");
        var texts = PairTexts.Of(stated, HardConflictGate.ReadNotes(real.Subject, real.Profile, asOf, findings), asOf, findings);
        return new(real.Subject, real.Profile, real.News, asOf, texts, HardConflictGate.CompareNationalIds(real.Subject, real.Profile),
            DirectNameBirthMatch.SuppliedBirth.Of(s, p), findings);
    }
}
