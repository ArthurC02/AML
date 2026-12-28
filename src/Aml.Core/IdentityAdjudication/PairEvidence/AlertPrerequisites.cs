using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal static class AlertPrerequisites
{
    internal static IReadOnlyList<Evidence> Of(ScreenedSubject s, SourceProfile p) => [NameEvidence(s, p), GenderEvidence(s, p), NationalityEvidence(s, p)];

    private static Evidence NameEvidence(ScreenedSubject s, SourceProfile p)
    {
        var organisation = p.ComparesNamesAsOrganisation(s) ? OrganisationNamesOf(s, p) : null;
        var (status, detail) = organisation?.Names.AsEvidence ?? NameComparison.CompareNames(s.Names, p.Names);
        var name = Prerequisite(EvidenceGroup.Name, status, detail) with { OrganisationNames = organisation };
        return organisation is null && NativeNames.Find(s.Names, p.Names, name) is var (customer, profile)
            ? name with
            {
                Detail = EvidenceDetails.WithCode(detail, ReasonCodes.NativeNameConflict),
                Note = EvidenceNoteWords.NativeNameDiffers(customer, p.ProfileKey, profile),
            }
            : name;
    }

    private static OrganisationNameEvidence OrganisationNamesOf(ScreenedSubject s, SourceProfile p) => new(
        OrganisationNames.Compare(s.Names, p.Names),
        OrganisationNames.Compare(s.Names.Where(CjkText.HasCjk), p.Names.Where(CjkText.HasCjk)),
        OrganisationNames.Compare(s.Names.Where(n => !CjkText.HasCjk(n)), p.Names.Where(n => !CjkText.HasCjk(n))));

    private static Evidence GenderEvidence(ScreenedSubject s, SourceProfile p)
    {
        var (subject, profile) = (SourceValues.ComparedGender(s.Gender), SourceValues.ComparedGender(p.Gender));
        var status = Compare(subject is null, profile is null, () => subject == profile);
        return Prerequisite(EvidenceGroup.Gender, status, status == ComparisonStatus.Conflict ? ReasonCodes.GenderConflict : null);
    }

    private static Evidence NationalityEvidence(ScreenedSubject s, SourceProfile p)
    {
        var (subject, profile) = (EvidenceBuilder.ComparedCountries(s.Nationalities), EvidenceBuilder.ComparedCountries(p.Citizenship));
        return Prerequisite(EvidenceGroup.Nationality, Compare(subject.Count == 0, profile.Count == 0, () => subject.Overlaps(profile)));
    }

    private static Evidence Prerequisite(EvidenceGroup g, ComparisonStatus status, string? detail = null) =>
        new(g, Direction.Prerequisite, status, Strength.None, detail);

    private static ComparisonStatus Compare(bool subjectMissing, bool profileMissing, Func<bool> agrees)
    {
        if (subjectMissing) return ComparisonStatus.SubjectMissing;
        if (profileMissing) return ComparisonStatus.ProfileMissing;
        return agrees() ? ComparisonStatus.Exact : ComparisonStatus.Conflict;
    }
}
