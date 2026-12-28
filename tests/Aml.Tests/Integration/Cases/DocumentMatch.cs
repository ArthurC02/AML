using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Tests.Integration.Cases;

public enum DocumentRule { B, BPrime, BPrimeOrNoCountry, BDoublePrimeExact, BDoublePrimeTolerance }

public static class DocumentMatch
{
    public static bool Matches(DocumentRule rule, ScreenedSubject subject, AlertResult alert) =>
        rule switch
        {
            DocumentRule.B or DocumentRule.BPrimeOrNoCountry => subject.Identification is { } doc
                && (alert.Profile.Identifications ?? []).Any(d => IdentificationNumbers.Key(doc.Number) == IdentificationNumbers.Key(d.Number)
                    && (rule == DocumentRule.B || doc.Type == d.Type && doc.Country == d.Country))
                && DirectDocumentMatch.NameHolds(alert.Identity.Evidence)
                && alert.Identity.HardConflict is null && DirectDocumentMatch.NothingAgainst(alert.Profile, alert.Identity.Evidence, alert.Identity.ReasonCodes),
            DocumentRule.BPrime => BPrime(alert),
            DocumentRule.BDoublePrimeExact => BPrime(alert) && AgreesExactly(subject.DateOfBirth, alert.Profile.DatesOfBirth),
            DocumentRule.BDoublePrimeTolerance => BPrime(alert) && alert.Identity.Evidence[EvidenceGroup.DateOfBirth].IsSupport,
            _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, null),
        };

    private static bool BPrime(AlertResult alert) =>
        alert.Identity.HardConflict is null && DirectDocumentMatch.Holds(alert.Profile, alert.Identity.Evidence, alert.Identity.ReasonCodes)
        && DirectDocumentMatch.Against(alert.Identity.Evidence, alert.Identity.ReasonCodes).Count == 0;

    public static bool AgreesExactly(PartialDate? customer, IReadOnlyList<PartialDate> list) =>
        customer is { } c && list.Any(d => (d is { Precision: DatePrecision.Day, Month: 1, Day: 1 } ? new PartialDate(d.Year) : d) is var x
            && x.Year == c.Year && (x.Month is null || x.Month == c.Month) && (x.Day is null || x.Day == c.Day));
}
