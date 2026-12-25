using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed class CandidatePair
{
    private CandidatePair(RealDates.Pair real, DateOnly? asOf, PairTexts texts, NationalIds ids, SuppliedBirth supplied, List<string> findings) =>
        (Subject, Profile, News, AsOf, Texts, Ids, Supplied, Findings) = (real.Subject, real.Profile, real.News, asOf, texts, ids, supplied, findings);

    internal ScreenedSubject Subject { get; }

    internal SourceProfile Profile { get; }

    internal IReadOnlyList<NewsItem> News { get; }

    internal DateOnly? AsOf { get; }

    internal PairTexts Texts { get; }

    internal NationalIds Ids { get; }

    internal SuppliedBirth Supplied { get; }

    internal List<string> Findings { get; }

    internal static CandidatePair Of(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, DateOnly? asOf)
    {
        var real = RealDates.Keep(s, p, news, asOf);
        var findings = real.Findings.ToList();
        if (RealDates.SuspectDeathChronology(real.Profile)) findings.Add($"{SharedKernel.Findings.FieldConflict}:{SharedKernel.Findings.DateOfDeathField}");
        var texts = PairTexts.Of(stated, PairNotes.ReadNotes(real.Subject, real.Profile, asOf, findings), asOf, findings);
        return new(real, asOf, texts, NationalIdComparison.CompareNationalIds(real.Subject, real.Profile),
            SuppliedBirth.Of(s, p), findings);
    }
}
