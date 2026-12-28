using System.Collections.ObjectModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal sealed class ComparedEvidence : ReadOnlyDictionary<EvidenceGroup, Evidence>
{
    private ComparedEvidence(Dictionary<EvidenceGroup, Evidence> groups) : base(groups)
    {
    }

    internal static ComparedEvidence Of(IEnumerable<Evidence> compared) => new(compared.ToDictionary(v => v.Group));

    internal Evidence Name => this[EvidenceGroup.Name];

    internal Evidence? DateOfBirth => this.GetValueOrDefault(EvidenceGroup.DateOfBirth);

    internal Evidence? Document => this.GetValueOrDefault(EvidenceGroup.IdentityDocument);

    internal bool Conflicts(EvidenceGroup group) => this.GetValueOrDefault(group)?.Status == ComparisonStatus.Conflict;

    internal bool AgreesExactly(EvidenceGroup group) => this.GetValueOrDefault(group)?.Status == ComparisonStatus.Exact;

    internal bool HasAnyConflict() => NativeNames.In(Name) || Values.Any(v => v.Status == ComparisonStatus.Conflict || v.Direction == Direction.Conflict);

    internal bool HasSupport(Strength atLeast = Strength.None) => Values.Any(v => v.IsSupport && v.Strength >= atLeast);

    internal bool HasStrongSupport() => HasSupport(Strength.High);

    internal bool IdentificationAgrees() => Document is { Direction: Direction.Support, Strength: Strength.Unique };

    internal ComparedEvidence With(Evidence changed) => new(new(this) { [changed.Group] = changed });

    internal ComparedEvidence Without(EvidenceGroup group) => Of(Values.Where(v => v.Group != group));
}
