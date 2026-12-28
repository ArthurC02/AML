using Aml.Core.IdentityAdjudication.PairEvidence.PairDates;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed record CandidatePair(RealDates.Pair Real, PairTexts Texts, NationalIds Ids, List<string> Findings)
{
    internal ScreenedSubject Subject => Real.Subject;

    internal SourceProfile Profile => Real.Profile;

    internal static CandidatePair Of(ScreenedPair supplied, IReadOnlyList<NewsStated> stated)
    {
        var real = RealDates.Keep(supplied);
        var findings = real.Findings.ToList();
        if (RealDates.SuspectDeathChronology(real.Profile)) findings.Add($"{SharedKernel.Findings.FieldConflict}:{SharedKernel.Findings.DateOfDeathField}");
        return new(real, PairTexts.Of(real.Kept, stated, findings), NationalIdComparison.CompareNationalIds(real.Subject, real.Profile), findings);
    }
}
