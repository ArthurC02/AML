using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.Cases;

public sealed record DocumentPersonScreening(
    [property: Description("來源文件人物鍵：網頁為 WEB:<documentId>-<n>，裁判書為 JY:<judgmentId>-<n>")] ProfileKey ProfileKey,
    [property: Description("來源文件所寫的姓名")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("誰讀出此人：RULE_READ（規則）或 MODEL_READ（只有新聞模型）")] PersonReadBy ReadBy,
    [property: Description("受檢對象姓名與此人姓名寫法的比對：EXACT 才成為候選人")] ComparisonStatus NameStatus,
    [property: Description("比對細節，見 /api/v1/codes；遮蔽的姓名為 REDACTED_NAME")] string? NameDetail,
    [property: Description("檢索方式：SOURCE_PAGE（案件指名的收到網頁）、SOURCE_SEARCH（網路搜尋找到的網頁）或 SOURCE_JUDGMENT（法院裁判書）")] RetrievalMode Mode,
    [property: Description("是否成為候選人（此人是一個 hit）：姓名 EXACT 時為 true")] bool Candidate);

public sealed record DocumentFirmScreening(
    [property: Description("來源文件公司鍵：網頁為 WEB:<documentId>-F<n>，裁判書為 JY:<judgmentId>-F<n>，n 為文件判斷中第幾個 FIRM 當事人")] ProfileKey ProfileKey,
    [property: Description("文件判斷所列的公司名稱，照原文")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("受檢對象名稱與此公司名稱的比對：FULL 全名相同、STEM 去除分支機構與一個公司類型後相同（4 字以上）、SHORT_STEM 同上但 2 或 3 字、DIFFERENT 不同、CROSS_SCRIPT 沒有共同的文字系統（未比對）、SUBJECT_UNNAMED 或 PROFILE_UNNAMED 一方沒有可比對的名稱；見 /api/v1/codes")] OrganisationNameLevel NameStatus,
    [property: Description("STEM、SHORT_STEM 時相同名稱主體的字數；其他時省略")] int? StemLength,
    [property: Description("是否成為候選人（此公司是一個 hit）：同一文件名稱相符（FULL、STEM 或 SHORT_STEM）的公司合為一個候選人，取相符最好的一個（FULL 先於 STEM，STEM 先於 SHORT_STEM，同層取名稱主體較長者，同等取先列者）")] bool Candidate,
    [property: Description("名稱相符但併入同一文件另一列候選人時，該候選人的 profileKey；其他時省略")] ProfileKey? SameAs = null);

public sealed record DocumentScreening(
    [property: Description("文件編號：網頁為正規化網址的 SHA-256，裁判書為其文件鍵的 SHA-256")] DocumentId DocumentId,
    [property: Description("文件上的每一個人與比對結果；不是候選人的人也列出，不會靜默略過")] IReadOnlyList<DocumentPersonScreening> Persons,
    [property: Description("文件判斷（類別、層級、當事人）；受檢對象是法人時，所列的公司（FIRM）比對為候選人並決定其條件，其餘只顯示；文件未判斷時省略")] PageJudgment? PageJudgment = null,
    [property: Description("受檢對象是法人且文件判斷為 JUDGED 時，文件判斷所列的每一個公司（FIRM）與比對結果，不是候選人的也列出；否則省略")] IReadOnlyList<DocumentFirmScreening>? Firms = null);

public static class DocumentCandidates
{
    public static DocumentScreening Screen(ScreenedSubject subject, DocumentRecord document, RetrievalMode mode = RetrievalMode.SourcePage) =>
        new(document.DocumentId, [.. (document.Persons ?? []).Select(p => Screen(subject, p, mode))], document.PageJudgment,
            subject.IsEntity && document.PageJudgment is { Status: PageJudgmentStatus.Judged } ? OneCandidate([.. Firms(document).Select(f => ScreenFirm(subject, f))]) : null);

    private static List<DocumentFirmScreening> OneCandidate(List<DocumentFirmScreening> rows)
    {
        if (rows.Where(r => r.Candidate).OrderBy(r => r.NameStatus).ThenByDescending(r => r.StemLength ?? 0).FirstOrDefault() is not { } best) return rows;
        return [.. rows.Select(r => !r.Candidate || r == best ? r : r with { Candidate = false, SameAs = best.ProfileKey })];
    }

    private static DocumentPersonScreening Screen(ScreenedSubject subject, DocumentPerson p, RetrievalMode mode)
    {
        var names = p.UnmaskedNames();
        var (status, detail) = names.Count == 0 ? (ComparisonStatus.ProfileMissing, EvidenceDetails.RedactedName) : NameComparison.CompareNames(subject.Names, names);
        return new(p.ProfileKey, p.Name, p.ReadBy, status, detail, mode, status == ComparisonStatus.Exact);
    }

    public static SourceProfile Profile(DocumentPerson p) =>
        new(p.ProfileKey, Gender: null, p.UnmaskedNames(), DatesOfBirth: [], Citizenship: [], AddressCountries: [], Categories: [], Keywords: [], Roles: [],
            Relationships: [], OfficialList: null, Findings: p.ReadBy == PersonReadBy.ModelRead ? [Findings.ModelRead] : [], Sources: []);

    public static NewsItem News(DocumentRecord document, DocumentPerson p) => News(document, p.ProfileKey);

    public static NewsItem News(DocumentRecord document, ProfileKey profileKey)
    {
        var update = document.PublishedOnSource == PublicationSource.UpdateDate;
        return new(profileKey.Id, document.JudgmentId is null ? document.DocumentId.ToString() : document.DocumentKey, document.Title ?? "", Uri.TryCreate(document.Url, UriKind.Absolute, out var u) ? u.Host : null,
            update ? null : document.PublishedOn, TextFolding.ForReading(document.Text ?? ""), document.Url,
            document.FetchedAt?.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), update ? document.PublishedOn : null);
    }

    public static DocumentRecord? Find(CaseInput input, ProfileKey profileKey) =>
        !profileKey.IsOfDocument ? null
        : (input.Documents ?? []).FirstOrDefault(document => (document.Persons ?? []).Any(p => p.ProfileKey == profileKey) || Firms(document).Any(f => f.Key == profileKey));

    public static IEnumerable<(ProfileKey Key, string Name)> Firms(DocumentRecord document) =>
        (document.PageJudgment is { Status: PageJudgmentStatus.Judged } j ? j.Parties : []).Where(p => p.Kind == PagePartyKind.Firm)
            .Select((p, i) => (ProfileKey.DocumentFirm(document.DocumentId, i + 1, document.JudgmentId), p.Name));

    private static DocumentFirmScreening ScreenFirm(ScreenedSubject subject, (ProfileKey Key, string Name) firm)
    {
        var names = OrganisationNames.Compare(subject.Names, [firm.Name]);
        return new(firm.Key, firm.Name, names.Level, names.StemLength, names.Agrees);
    }

    public static SourceProfile FirmProfile(IReadOnlyList<DocumentFirmScreening> firms, DocumentFirmScreening candidate) =>
        FirmProfile(candidate.ProfileKey, [.. firms.Where(f => f.ProfileKey == candidate.ProfileKey || f.SameAs == candidate.ProfileKey).Select(f => f.Name)]);

    public static SourceProfile FirmProfile(ProfileKey profileKey, IReadOnlyList<string> names) =>
        new(profileKey, Gender: null, names, DatesOfBirth: [], Citizenship: [], AddressCountries: [], Categories: [], Keywords: [], Roles: [],
            Relationships: [], OfficialList: null, Findings: [], Sources: [], RecordType: EntityRecordType);

    public const string EntityRecordType = "Entity";
}

public static class DocumentSnapshots
{
    private const string Prefix = "網頁_", FoundPrefix = "搜尋網頁_", JudgmentPrefix = "裁判書_", Extension = ".json";

    public static string FileName(DocumentId documentId) => Prefix + documentId + Extension;

    public static string FoundFileName(DocumentId documentId) => FoundPrefix + documentId + Extension;

    public static string JudgmentFileName(DocumentId documentId) => JudgmentPrefix + documentId + Extension;

    public static bool IsFile(string name) => IsReceived(name) || IsFound(name) || IsJudgment(name);

    public static bool IsReceived(string name) => IsFile(name, Prefix);

    public static bool IsFound(string name) => IsFile(name, FoundPrefix);

    public static bool IsJudgment(string name) => IsFile(name, JudgmentPrefix);

    public static IEnumerable<string> OnePerDocument(IEnumerable<string> names)
    {
        string[] order = [JudgmentPrefix, Prefix, FoundPrefix];
        return order.SelectMany(prefix => names.Where(n => IsFile(n, prefix)).Select(n => (Name: n, Document: ProfileFileNames.LastSegment(n)[prefix.Length..])))
            .DistinctBy(f => f.Document, StringComparer.Ordinal).Select(f => f.Name);
    }

    private static bool IsFile(string name, string prefix) =>
        ProfileFileNames.LastSegment(name) is var n && n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    public static string TextHash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
