using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests.Integration.Cases;

public enum DocumentRule { B, BPrime, BPrimeOrNoCountry, BDoublePrimeExact, BDoublePrimeTolerance }

public static class DocumentMatch
{
    public static bool Matches(DocumentRule rule, ScreenedSubject subject, HitResult hit) =>
        rule switch
        {
            DocumentRule.B or DocumentRule.BPrimeOrNoCountry => subject.Document is { } doc
                && (hit.Profile.Documents ?? []).Any(d => DocumentNumbers.Key(doc.Number) == DocumentNumbers.Key(d.Number)
                    && (rule == DocumentRule.B || doc.Type == d.Type && doc.Country == d.Country))
                && DirectDocumentMatch.NameHolds(hit.Identity.Evidence)
                && hit.Identity.HardConflict is null && DirectDocumentMatch.NothingAgainst(hit.Profile, hit.Identity.Evidence, hit.Identity.ReasonCodes),
            DocumentRule.BPrime => BPrime(hit),
            DocumentRule.BDoublePrimeExact => BPrime(hit) && AgreesExactly(subject.DateOfBirth, hit.Profile.DatesOfBirth),
            DocumentRule.BDoublePrimeTolerance => BPrime(hit) && hit.Identity.Evidence[EvidenceGroup.DateOfBirth].IsSupport,
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, null),
        };

    private static bool BPrime(HitResult hit) =>
        hit.Identity.HardConflict is null && DirectDocumentMatch.Holds(hit.Profile, hit.Identity.Evidence, hit.Identity.ReasonCodes)
        && DirectDocumentMatch.Against(hit.Identity.Evidence, hit.Identity.ReasonCodes).Count == 0;

    public static bool AgreesExactly(PartialDate? customer, IReadOnlyList<PartialDate> list) =>
        customer is { } c && list.Any(d => (d is { Precision: DatePrecision.Day, Month: 1, Day: 1 } ? new PartialDate(d.Year) : d) is var x
            && x.Year == c.Year && (x.Month is null || x.Month == c.Month) && (x.Day is null || x.Day == c.Day));
}
