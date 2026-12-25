using System.ComponentModel;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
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
    [property: Description("資料品質 finding")] IReadOnlyList<string> Findings,
    [property: Description("名單引用的來源")] IReadOnlyList<SourceReference> Sources,
    [property: Description("身分證件")] IReadOnlyList<Document>? Documents = null,
    [property: Description("地址")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string>? AddressLines = null,
    [property: Description("死亡日期")][property: Sensitivity(Sensitivity.Personal)] PartialDate? DateOfDeath = null,
    [property: Description("記錄類型：Person 或組織、船舶等")] string RecordType = "Person",
    [property: Description("非證件的識別碼")] IReadOnlyList<OtherIdentifier>? OtherIdentifiers = null,
    [property: Description("指控相關國家")] IReadOnlyList<string>? AllegationCountries = null,
    [property: Description("居住國家（Resident of）；不是國籍，不參與比對")] IReadOnlyList<string>? ResidenceCountries = null,
    [property: Description("名單記載是否已故（已故?）；未記載或無法讀取時為 null")] bool? Deceased = null,
    [property: Description("名單的英文附註（Watchlist ProfileNotes），依原文保存並依標籤分段；只讀其中名單人物事件的日期，作身分的年齡提示（AGE_IMPLAUSIBLE_AT_DOCUMENT，不自動判定），以及為名單人物所載的出生日期，作覆核提示（NOTES_BIRTH_DATE_CONFLICT，相差逾 2 年時提示並阻止證件直接相符，不自動判定）；其餘不參與判斷。沒有附註時為 null")] ProfileNotes? Notes = null)
{
    public IReadOnlyList<PartialDate>? DeathDateCandidates { get; init; }

    [Description("官方名單有多列時，第一列以外的各列；名單條件取最嚴重的一列")]
    public IReadOnlyList<OfficialListEntry>? FurtherOfficialLists { get; init; }

    /// <summary>A blank type is not a person: the reader writes Person only when the field is absent, so an empty one says nothing.</summary>
    internal bool IsPersonRecord => !string.IsNullOrWhiteSpace(RecordType) && TypeWords.HoldsNaturalPerson(RecordType);

    internal bool IsVesselRecord => TypeWords.VesselTypes.Contains(FoldedRecordType);

    private string FoldedRecordType => TextFolding.Nfkc(RecordType).Trim();

    private static readonly HashSet<string> OrganisationRecordTypes = new(StringComparer.OrdinalIgnoreCase) { "Entity", "Organization", "Organisation", "Company" };

    internal bool IsOrganisationRecord => OrganisationRecordTypes.Contains(FoldedRecordType);

    /// <summary>A vessel record's names are compared as a person's.</summary>
    internal bool ComparesNamesAsOrganisation(ScreenedSubject subject) => subject.IsEntity && IsOrganisationRecord;
}
