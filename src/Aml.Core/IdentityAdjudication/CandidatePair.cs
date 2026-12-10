using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication;

/// <summary>
/// A subject and a candidate Profile prepared once for the rules: only real dates on or before the analysis date kept
/// (<see cref="RealDates"/>); <see cref="Supplied"/> keeps the birth dates as supplied, before any was dropped.
/// </summary>
internal sealed class CandidatePair
{
    private CandidatePair(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<NewsItem> news, DateOnly? asOf, PairTexts texts,
        HardConflictGate.NationalIds ids, DirectNameBirthMatch.SuppliedBirth supplied, List<string> findings) =>
        (Subject, Profile, News, AsOf, Texts, Ids, Supplied, Findings) = (subject, profile, news, asOf, texts, ids, supplied, findings);

    internal ScreenedSubject Subject { get; }

    internal SourceProfile Profile { get; }

    internal IReadOnlyList<NewsItem> News { get; }

    /// <summary>Null where no future bound applies.</summary>
    internal DateOnly? AsOf { get; }

    internal PairTexts Texts { get; }

    internal HardConflictGate.NationalIds Ids { get; }

    internal DirectNameBirthMatch.SuppliedBirth Supplied { get; }

    internal List<string> Findings { get; }

    /// <summary><paramref name="stated"/> holds one reading per item, in the order of <paramref name="news"/>.</summary>
    internal static CandidatePair Of(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, DateOnly? asOf)
    {
        var real = RealDates.Keep(s, p, news, asOf);
        var findings = real.Findings.ToList();
        if (HardConflictGate.SuspectDeathChronology(real.Profile)) findings.Add($"{SharedKernel.Findings.FieldConflict}:{SharedKernel.Findings.DateOfDeathField}");
        var texts = PairTexts.Of(stated, HardConflictGate.ReadNotes(real.Subject, real.Profile, asOf, findings), asOf, findings);
        return new(real.Subject, real.Profile, real.News, asOf, texts, HardConflictGate.CompareNationalIds(real.Subject, real.Profile),
            DirectNameBirthMatch.SuppliedBirth.Of(s, p), findings);
    }
}
