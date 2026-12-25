using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.Cases;

public sealed record PagePersonScreening(
    [property: Description("來源文件人物鍵：網頁為 WEB:<pageId>-<n>，裁判書為 JY:<judgmentId>-<n>")] ProfileKey ProfileKey,
    [property: Description("來源文件所寫的姓名")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("誰讀出此人：RULE_READ（規則）或 MODEL_READ（只有新聞模型）")] PersonReadBy ReadBy,
    [property: Description("受檢對象姓名與此人姓名寫法的比對：EXACT 才成為候選人")] ComparisonStatus NameStatus,
    [property: Description("比對細節，見 /api/v1/codes；遮蔽的姓名為 REDACTED_NAME")] string? NameDetail,
    [property: Description("檢索方式：SOURCE_PAGE（案件指名的收到網頁）、SOURCE_SEARCH（網路搜尋找到的網頁）或 SOURCE_JUDGMENT（法院裁判書）")] RetrievalMode Mode,
    [property: Description("是否成為候選人（此人是一個 hit）：姓名 EXACT 時為 true")] bool Candidate);

public sealed record PageFirmScreening(
    [property: Description("來源文件公司鍵：網頁為 WEB:<pageId>-F<n>，裁判書為 JY:<judgmentId>-F<n>，n 為文件判斷中第幾個 FIRM 當事人")] ProfileKey ProfileKey,
    [property: Description("文件判斷所列的公司名稱，照原文")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("受檢對象名稱與此公司名稱的比對：FULL 全名相同、STEM 去除分支機構與一個公司類型後相同（4 字以上）、SHORT_STEM 同上但 2 或 3 字、DIFFERENT 不同、CROSS_SCRIPT 沒有共同的文字系統（未比對）、SUBJECT_UNNAMED 或 PROFILE_UNNAMED 一方沒有可比對的名稱；見 /api/v1/codes")] OrganisationNameLevel NameStatus,
    [property: Description("STEM、SHORT_STEM 時相同名稱主體的字數；其他時省略")] int? StemLength,
    [property: Description("是否成為候選人（此公司是一個 hit）：同一文件名稱相符（FULL、STEM 或 SHORT_STEM）的公司合為一個候選人，取相符最好的一個（FULL 先於 STEM，STEM 先於 SHORT_STEM，同層取名稱主體較長者，同等取先列者）")] bool Candidate,
    [property: Description("名稱相符但併入同一文件另一列候選人時，該候選人的 profileKey；其他時省略")] ProfileKey? SameAs = null);

public sealed record PageScreening(
    [property: Description("文件編號：網頁為正規化網址的 SHA-256，裁判書為其文件鍵的 SHA-256")] PageId PageId,
    [property: Description("文件上的每一個人與比對結果；不是候選人的人也列出，不會靜默略過")] IReadOnlyList<PagePersonScreening> Persons,
    [property: Description("文件判斷（類別、層級、當事人）；受檢對象是法人時，所列的公司（FIRM）比對為候選人並決定其條件，其餘只顯示；文件未判斷時省略")] PageJudgment? Judgment = null,
    [property: Description("受檢對象是法人且文件判斷為 JUDGED 時，文件判斷所列的每一個公司（FIRM）與比對結果，不是候選人的也列出；否則省略")] IReadOnlyList<PageFirmScreening>? Firms = null);

/// <summary>A page's person matched like a list Profile, the page as its attached news (external-sources.md#common-path).</summary>
public static class PageCandidates
{
    public static PageScreening Screen(ScreenedSubject subject, PageRecord page, RetrievalMode mode = RetrievalMode.SourcePage) =>
        new(page.PageId, [.. (page.Persons ?? []).Select(p => Screen(subject, p, mode))], page.Judgment,
            subject.IsEntity && page.Judgment is { Status: PageJudgmentStatus.Judged } ? OneCandidate([.. Firms(page).Select(f => ScreenFirm(subject, f))]) : null);

    // One firm, one hit a page: the other agreeing rows name the best in SameAs.
    private static List<PageFirmScreening> OneCandidate(List<PageFirmScreening> rows)
    {
        if (rows.Where(r => r.Candidate).OrderBy(r => r.NameStatus).ThenByDescending(r => r.StemLength ?? 0).FirstOrDefault() is not { } best) return rows;
        return [.. rows.Select(r => !r.Candidate || r == best ? r : r with { Candidate = false, SameAs = best.ProfileKey })];
    }

    private static PagePersonScreening Screen(ScreenedSubject subject, PagePerson p, RetrievalMode mode)
    {
        var names = p.UnmaskedNames();
        var (status, detail) = names.Count == 0 ? (ComparisonStatus.ProfileMissing, EvidenceDetails.RedactedName) : NameComparison.CompareNames(subject.Names, names);
        return new(p.ProfileKey, p.Name, p.ReadBy, status, detail, mode, status == ComparisonStatus.Exact);
    }

    /// <summary>Its unmasked written names alone: nothing else is a field of the page.</summary>
    public static SourceProfile Profile(PagePerson p) =>
        new(p.ProfileKey, Gender: null, p.UnmaskedNames(), DatesOfBirth: [], Citizenship: [], AddressCountries: [], Categories: [], Keywords: [], Roles: [],
            Relationships: [], OfficialList: null, Findings: p.ReadBy == PersonReadBy.ModelRead ? [Findings.ModelRead] : [], Sources: []);

    /// <summary>Never the fetch date; an update date is shown only, as it can lie years from the report.</summary>
    public static NewsItem News(PageRecord page, PagePerson p) => News(page, p.ProfileKey);

    public static NewsItem News(PageRecord page, ProfileKey profileKey)
    {
        var update = page.PublishedOnSource == PublicationSource.UpdateDate;
        return new(profileKey.Id, page.JudgmentId is null ? page.PageId.ToString() : page.DocumentKey, page.Title ?? "", Uri.TryCreate(page.Url, UriKind.Absolute, out var u) ? u.Host : null,
            update ? null : page.PublishedOn, TextFolding.ForReading(page.Text ?? ""), page.Url,
            page.FetchedAt?.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), update ? page.PublishedOn : null);
    }

    public static PageRecord? Find(CaseInput input, ProfileKey profileKey) =>
        !profileKey.IsOfDocument ? null
        : (input.Pages ?? []).FirstOrDefault(page => (page.Persons ?? []).Any(p => p.ProfileKey == profileKey) || Firms(page).Any(f => f.Key == profileKey));

    public static IEnumerable<(ProfileKey Key, string Name)> Firms(PageRecord page) =>
        (page.Judgment is { Status: PageJudgmentStatus.Judged } j ? j.Parties : []).Where(p => p.Kind == PagePartyKind.Firm)
            .Select((p, i) => (ProfileKey.PageFirm(page.PageId, i + 1, page.JudgmentId), p.Name));

    private static PageFirmScreening ScreenFirm(ScreenedSubject subject, (ProfileKey Key, string Name) firm)
    {
        var names = OrganisationNames.Compare(subject.Names, [firm.Name]);
        return new(firm.Key, firm.Name, names.Level, names.StemLength, names.Agrees);
    }

    public static SourceProfile FirmProfile(IReadOnlyList<PageFirmScreening> firms, PageFirmScreening candidate) =>
        FirmProfile(candidate.ProfileKey, [.. firms.Where(f => f.ProfileKey == candidate.ProfileKey || f.SameAs == candidate.ProfileKey).Select(f => f.Name)]);

    public static SourceProfile FirmProfile(ProfileKey profileKey, IReadOnlyList<string> names) =>
        new(profileKey, Gender: null, names, DatesOfBirth: [], Citizenship: [], AddressCountries: [], Categories: [], Keywords: [], Roles: [],
            Relationships: [], OfficialList: null, Findings: [], Sources: [], RecordType: EntityRecordType);

    /// <summary>As the vendor's export writes it.</summary>
    public const string EntityRecordType = "Entity";
}

/// <summary>Kept with the input files, never on the page record: a re-analysis reads the same text and persons.</summary>
public static class PageSnapshots
{
    private const string Prefix = "網頁_", FoundPrefix = "搜尋網頁_", JudgmentPrefix = "裁判書_", Extension = ".json";

    public static string FileName(PageId pageId) => Prefix + pageId + Extension;

    /// <summary>Pinned by the SEARCH_WEB job; its persons are screened as SOURCE_SEARCH.</summary>
    public static string FoundFileName(PageId pageId) => FoundPrefix + pageId + Extension;

    /// <summary>Pinned by the LOOK_UP_JUDGMENTS job.</summary>
    public static string JudgmentFileName(PageId pageId) => JudgmentPrefix + pageId + Extension;

    public static bool IsFile(string name) => IsReceived(name) || IsFound(name) || IsJudgment(name);

    public static bool IsReceived(string name) => IsFile(name, Prefix);

    public static bool IsFound(string name) => IsFile(name, FoundPrefix);

    public static bool IsJudgment(string name) => IsFile(name, JudgmentPrefix);

    /// <summary>The one file read of each document: the looked-up judgment before the same one named by its page id, which no lookup
    /// reads again; a page received before the same one found.</summary>
    public static IEnumerable<string> OnePerDocument(IEnumerable<string> names)
    {
        string[] order = [JudgmentPrefix, Prefix, FoundPrefix];
        return order.SelectMany(prefix => names.Where(n => IsFile(n, prefix)).Select(n => (Name: n, Document: ProfileFileNames.LastSegment(n)[prefix.Length..])))
            .DistinctBy(f => f.Document, StringComparer.Ordinal).Select(f => f.Name);
    }

    private static bool IsFile(string name, string prefix) =>
        ProfileFileNames.LastSegment(name) is var n && n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The version of the text, whatever else of the body changed.</summary>
    public static string TextHash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
