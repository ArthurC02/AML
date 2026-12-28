using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal static class AlertPrerequisites
{
    internal static readonly IReadOnlySet<EvidenceGroup> Groups = new HashSet<EvidenceGroup> { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality };

    internal static Evidence NameEvidence(ScreenedSubject subject, SourceProfile profile)
    {
        var organisation = profile.ComparesNamesAsOrganisation(subject) ? OrganisationNamesOf(subject.Names, profile.Names) : null;
        var (status, detail) = organisation?.Names.AsEvidence ?? NameComparison.CompareNames(subject.Names, profile.Names);
        var name = Prerequisite(EvidenceGroup.Name, status, detail) with { OrganisationNames = organisation };
        return organisation is null && NativeNames.Find(subject.Names, profile.Names, name) is var (customerForm, profileForm)
            ? name with
            {
                Detail = EvidenceDetails.WithCode(detail, ReasonCodes.NativeNameConflict),
                Note = EvidenceNoteWords.NativeNameDiffers(customerForm, profile.ProfileKey, profileForm),
            }
            : name;
    }

    private static OrganisationNameEvidence OrganisationNamesOf(IReadOnlyList<string> subject, IReadOnlyList<string> profile) => new(
        OrganisationNames.Compare(subject, profile),
        OrganisationNames.Compare(subject.Where(CjkText.HasCjk), profile.Where(CjkText.HasCjk)),
        OrganisationNames.Compare(subject.Where(n => !CjkText.HasCjk(n)), profile.Where(n => !CjkText.HasCjk(n))));

    internal static Evidence GenderEvidence(Gender? subject, Gender? profile)
    {
        var status = Compare(subject is null, profile is null, () => subject == profile);
        return Prerequisite(EvidenceGroup.Gender, status, status == ComparisonStatus.Conflict ? ReasonCodes.GenderConflict : null);
    }

    internal static Evidence NationalityEvidence(HashSet<CountryCode> subject, HashSet<CountryCode> profile) =>
        Prerequisite(EvidenceGroup.Nationality, Compare(subject.Count == 0, profile.Count == 0, () => subject.Overlaps(profile)));

    private static Evidence Prerequisite(EvidenceGroup group, ComparisonStatus status, string? detail = null) =>
        new(group, Direction.Prerequisite, status, Strength.None, detail);

    private static ComparisonStatus Compare(bool subjectMissing, bool profileMissing, Func<bool> agrees)
    {
        if (subjectMissing) return ComparisonStatus.SubjectMissing;
        if (profileMissing) return ComparisonStatus.ProfileMissing;
        return agrees() ? ComparisonStatus.Exact : ComparisonStatus.Conflict;
    }
}
