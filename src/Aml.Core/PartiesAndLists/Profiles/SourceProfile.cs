using System.ComponentModel;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.Normalization.Identifications;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record SourceProfile(
    [property: Description("名單鍵（DJ:<名單編號>）")] ProfileKey ProfileKey,
    [property: Description("性別")] Gender? Gender,
    [property: Description("姓名與別名")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> Names,
    [property: Description("出生日期（可能只有年或年月）")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<PartialDate> DatesOfBirth,
    [property: Description("國籍（ISO 3166-1 alpha-2）")] IReadOnlyList<string> Citizenship,
    [property: Description("地址國家")] IReadOnlyList<string> AddressCountries,
    [property: Description("名單類別")] IReadOnlyList<SourceCategory> Categories,
    [property: Description("關鍵字")] IReadOnlyList<string> Keywords,
    [property: Description("職務")] IReadOnlyList<ProfileRole> Roles,
    [property: Description("關係人")] IReadOnlyList<ProfileRelationship> Relationships,
    [property: Description("官方名單記錄")] OfficialListEntry? OfficialList,
    [property: Description("資料品質 finding")] IReadOnlyList<Finding> Findings,
    [property: Description("名單引用的來源")] IReadOnlyList<SourceReference> Sources,
    [property: Description("身分證件")] IReadOnlyList<PartyIdentification>? Identifications = null,
    [property: Description("地址")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string>? AddressLines = null,
    [property: Description("死亡日期")][property: Sensitivity(Sensitivity.Personal)] PartialDate? DateOfDeath = null,
    [property: Description("記錄類型：Person 或組織、船舶等")] string RecordType = "Person",
    [property: Description("非證件的識別碼")] IReadOnlyList<OtherIdentifier>? OtherIdentifiers = null,
    [property: Description("指控相關國家")] IReadOnlyList<string>? AllegationCountries = null,
    [property: Description("居住國家（Resident of）；不是國籍，不參與比對")] IReadOnlyList<string>? ResidenceCountries = null,
    [property: Description("名單記載是否已故（已故?）；未記載或無法讀取時為 null")] bool? Deceased = null,
    [property: Description("名單的英文附註（Watchlist ProfileNotes），依原文保存並依標籤分段；只讀其中名單人物事件的日期，作身分的年齡提示（AGE_IMPLAUSIBLE_AT_DOCUMENT，不自動判定），以及為名單人物所載的出生日期，作覆核提示（NOTES_BIRTH_DATE_CONFLICT，相差逾 2 年時提示並阻止證件直接相符，不自動判定）；其餘不參與判斷。沒有附註時為 null")] ProfileNotes? Notes = null)
{
    private const string EntityRecordType = "Entity";

    private static readonly HashSet<string> OrganisationRecordTypes = new(StringComparer.OrdinalIgnoreCase) { EntityRecordType, "Organization", "Organisation", "Company" };

    public static SourceProfile OfNames(ProfileKey profileKey, IReadOnlyList<string> names) =>
        new(profileKey, Gender: null, names, DatesOfBirth: [], Citizenship: [], AddressCountries: [], Categories: [], Keywords: [], Roles: [],
            Relationships: [], OfficialList: null, Findings: [], Sources: []);

    public static SourceProfile OfFirm(ProfileKey profileKey, IReadOnlyList<string> names) => OfNames(profileKey, names) with { RecordType = EntityRecordType };

    public IReadOnlyList<PartialDate>? DeathDateCandidates { get; init; }

    [Description("名單記錄的狀態（狀態），依原文；只供人員查看，不參與判斷")]
    public string? RecordStatus { get; init; }

    internal bool IsRecordedAsActive => RecordStatus is null || OfficialListEntry.IsActiveStatus(RecordStatus);

    internal IReadOnlyList<PartialDate> DeathDates => DeathDateCandidates ?? (DateOfDeath is { } day ? [day] : []);

    internal bool IsRecordedAsDead => Deceased == true || DeathDates.Count > 0;

    [Description("官方名單有多列時，第一列以外的各列；名單條件取最嚴重的一列")]
    public IReadOnlyList<OfficialListEntry>? FurtherOfficialLists { get; init; }

    internal bool IsPersonRecord => !string.IsNullOrWhiteSpace(RecordType) && TypeWords.HoldsNaturalPerson(RecordType);

    internal bool IsVesselRecord => TypeWords.IsVessel(RecordType);

    internal bool IsOrganisationRecord => OrganisationRecordTypes.Contains(TextFolding.Nfkc(RecordType).Trim());

    internal StatedCountries StatedCitizenship => new(Citizenship, Findings, FieldLabels.Citizenship);

    internal bool ComparesNamesAsOrganisation(ScreenedSubject subject) => subject.IsEntity && IsOrganisationRecord;

    internal List<string> LatinNames() => [.. Names.Where(n => n.Any(char.IsAsciiLetter))];

    internal IEnumerable<Employment> Employments() =>
        Roles.Select(r => new Employment(r.Organization, r.Title, r.From, r.To))
            .Concat(Relationships.Where(r => r.IsEmployer()).Select(r => new Employment(r.Name, null, null, null)));

    internal bool HoldsNumber(TaiwanNationalId id) =>
        (Identifications ?? []).Any(d => id.IsWrittenIn(d.Number)) || (OtherIdentifiers ?? []).Any(d => id.IsWrittenIn(d.Number));

    internal bool HasImpossibleDateOfDeath() => DateOfDeath is { } death && DatesOfBirth.Any(death.IsBefore);

    internal bool HasSuspectDateOfDeath() => HasImpossibleDateOfDeath() || Findings.Contains(Finding.DeathDatesDiffer);

    internal bool DeceasedFlagContradictsDate() => Deceased == false && DateOfDeath is not null;

    internal bool IsSuspect() =>
        HasSuspectDateOfDeath()
        || Findings.Any(f => f.Code == SharedKernel.Findings.Unparseable && f.Place is not (FieldLabels.Gender or FieldLabels.IdentificationNumber));
}
