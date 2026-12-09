using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.Normalization;
using Aml.Core.Pages;
using Aml.Core.Retrieval;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Cases;

/// <summary>How the screened subject's names compared with one person of a page, and whether that made the person a candidate.</summary>
public sealed record PagePersonScreening(
    [property: Description("網頁人物鍵（WEB:<pageId>-<n>）")] string ProfileKey,
    [property: Description("網頁所寫的姓名")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("誰讀出此人：RULE_READ（規則）或 MODEL_READ（只有新聞模型）")] PersonReadBy ReadBy,
    [property: Description("受檢對象姓名與此人姓名寫法的比對：EXACT 才成為候選人")] ComparisonStatus NameStatus,
    [property: Description("比對細節，見 /api/codes；遮蔽的姓名為 REDACTED_NAME")] string? NameDetail,
    [property: Description("檢索方式：SOURCE_PAGE（案件指名的收到網頁）或 SOURCE_SEARCH（網路搜尋找到的網頁）")] RetrievalMode Mode,
    [property: Description("是否成為候選人（此人是一個 hit）：姓名 EXACT 時為 true")] bool Candidate);

/// <summary>How a legal-person subject's names compared with one firm a page's judgment names, and whether that made it a candidate.</summary>
public sealed record PageFirmScreening(
    [property: Description("網頁公司鍵（WEB:<pageId>-F<n>，n 為網頁判斷中第幾個 FIRM 當事人）")] string ProfileKey,
    [property: Description("網頁判斷所列的公司名稱，照網頁原文")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("受檢對象名稱與此公司名稱的比對：FULL 全名相同、STEM 去除分支機構與一個公司類型後相同（4 字以上）、SHORT_STEM 同上但 2 或 3 字、DIFFERENT 不同、CROSS_SCRIPT 沒有共同的文字系統（未比對）、SUBJECT_UNNAMED 或 PROFILE_UNNAMED 一方沒有可比對的名稱；見 /api/codes")] OrganisationNameLevel NameStatus,
    [property: Description("STEM、SHORT_STEM 時相同名稱主體的字數；其他時省略")] int? StemLength,
    [property: Description("是否成為候選人（此公司是一個 hit）：同一網頁名稱相符（FULL、STEM 或 SHORT_STEM）的公司合為一個候選人，取相符最好的一個（FULL 先於 STEM，STEM 先於 SHORT_STEM，同層取名稱主體較長者，同等取先列者）")] bool Candidate,
    [property: Description("名稱相符但併入同一網頁另一列候選人時，該候選人的 profileKey；其他時省略")] string? SameAs = null);

/// <summary>One page a revision screened the subject against: every person it names, candidate or not.</summary>
public sealed record PageScreening(
    [property: Description("網頁編號")] string PageId,
    [property: Description("網頁上的每一個人與比對結果；不是候選人的人也列出，不會靜默略過")] IReadOnlyList<PagePersonScreening> Persons,
    [property: Description("網頁判斷（類別、層級、當事人）；受檢對象是法人時，所列的公司（FIRM）比對為候選人並決定其條件，其餘只顯示；網頁未判斷時省略")] PageJudgment? Judgment = null,
    [property: Description("受檢對象是法人且網頁判斷為 JUDGED 時，網頁判斷所列的每一個公司（FIRM）與比對結果，不是候選人的也列出；否則省略")] IReadOnlyList<PageFirmScreening>? Firms = null);

/// <summary>
/// A person read from a received page as a source record matched like a list Profile (external-sources.md#common-path):
/// a candidate when one of its written names is EXACT against the subject's (the identity pipeline's own name comparison),
/// mapped to a <see cref="SourceProfile"/> that carries only names, and to the page's text as the attached news, so the
/// age, birth date and gender stated next to the name are compared exactly as for attached news.
/// </summary>
public static class PageCandidates
{
    // Masking characters of published judgments and some reports (王○明): the name key drops them, so 王○明 would read as 王明.
    private static readonly char[] MaskCharacters = TextCharacters.PageNameMasks.ToCharArray();

    /// <summary>The page's persons, and for a legal-person subject the firms its judgment names (null for a natural person, or
    /// a page not JUDGED). <paramref name="mode"/>: SOURCE_SEARCH for a page the grounding search found, else SOURCE_PAGE.</summary>
    public static PageScreening Screen(ScreenedSubject subject, PageRecord page, RetrievalMode mode = RetrievalMode.SourcePage) =>
        new(page.PageId, [.. (page.Persons ?? []).Select(p => Screen(subject, p, mode))], page.Judgment,
            subject.IsEntity && page.Judgment is { Status: PageJudgmentStatus.Judged } ? OneCandidate([.. Firms(page).Select(f => ScreenFirm(subject, f))]) : null);

    // One firm, one hit a page: of the agreeing rows the best (FULL, then the longer stem, then the earlier party) is the
    // candidate; the other agreeing rows name it in SameAs.
    private static List<PageFirmScreening> OneCandidate(List<PageFirmScreening> rows)
    {
        if (rows.Where(r => r.Candidate).OrderBy(r => r.NameStatus).ThenByDescending(r => r.StemLength ?? 0).FirstOrDefault() is not { } best) return rows;
        return [.. rows.Select(r => !r.Candidate || r == best ? r : r with { Candidate = false, SameAs = best.ProfileKey })];
    }

    private static PagePersonScreening Screen(ScreenedSubject subject, PagePerson p, RetrievalMode mode)
    {
        var names = Names(p);
        var (status, detail) = names.Count == 0 ? (ComparisonStatus.ProfileMissing, EvidenceDetails.RedactedName) : NameComparison.CompareNames(subject.Names, names);
        return new(p.ProfileKey, p.Name, p.ReadBy, status, detail, mode, status == ComparisonStatus.Exact);
    }

    /// <summary>The person as a source record: its unmasked written names, the full name first; nothing else is a field of the page.</summary>
    public static SourceProfile Profile(PagePerson p) =>
        new(p.ProfileKey, Gender: null, Names(p), DatesOfBirth: [], Citizenship: [], AddressCountries: [], Categories: [], Keywords: [], Roles: [],
            Relationships: [], OfficialList: null, Findings: p.ReadBy == PersonReadBy.ModelRead ? [Findings.ModelRead] : [], Sources: []);

    /// <summary>
    /// The page as the person's attached text: its URL, title, host, the publication date the page states as the report date
    /// (null when MISSING, never the fetch date) and the fetch date as the retrieval date. An update date standing in for a
    /// publication date (UPDATE_DATE) is shown only: no report date, so a stated age on the page is not compared
    /// (identity-adjudication.md#two-year-conflict-on-stated-values), since a site's update date can lie years from it.
    /// </summary>
    public static NewsItem News(PageRecord page, PagePerson p) => News(page, p.ProfileKey);

    /// <summary>As <see cref="News(PageRecord, PagePerson)"/>, for the person or firm of the page with <paramref name="profileKey"/>.</summary>
    public static NewsItem News(PageRecord page, string profileKey)
    {
        var update = page.PublishedOnSource == PublicationSource.UpdateDate;
        return new(ProfileKeys.IdOf(profileKey), page.PageId, page.Title ?? "", Uri.TryCreate(page.Url, UriKind.Absolute, out var u) ? u.Host : null,
            update ? null : page.PublishedOn, TextFolding.ForReading(page.Text ?? ""), page.Url,
            page.FetchedAt?.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), update ? page.PublishedOn : null);
    }

    /// <summary>The page behind a WEB: key of this input, a person's or a firm's; null for any other key.</summary>
    public static PageRecord? Find(CaseInput input, string profileKey) =>
        !ProfileKeys.IsWeb(profileKey) ? null
        : (input.Pages ?? []).FirstOrDefault(page => (page.Persons ?? []).Any(p => p.ProfileKey == profileKey) || Firms(page).Any(f => f.Key == profileKey));

    /// <summary>The FIRM parties of a page judged JUDGED, in the judgment's order, each with its key (WEB:&lt;pageId&gt;-F&lt;n&gt;);
    /// none for a page not judged or UNANSWERED.</summary>
    public static IEnumerable<(string Key, string Name)> Firms(PageRecord page) =>
        (page.Judgment is { Status: PageJudgmentStatus.Judged } j ? j.Parties : []).Where(p => p.Kind == PagePartyKind.Firm)
            .Select((p, i) => (ProfileKeys.PageFirmKey(page.PageId, i + 1), p.Name));

    // A firm the page names, against a legal-person subject: a candidate on a full or stem name agreement.
    private static PageFirmScreening ScreenFirm(ScreenedSubject subject, (string Key, string Name) firm)
    {
        var names = OrganisationNames.Compare(subject.Names, [firm.Name]);
        return new(firm.Key, firm.Name, names.Level, names.StemLength, names.Agrees);
    }

    /// <summary>The candidate firm of a page's rows as a source record: the names of the candidate and of every row the same
    /// as it, in the judgment's order.</summary>
    public static SourceProfile FirmProfile(IReadOnlyList<PageFirmScreening> firms, PageFirmScreening candidate) =>
        FirmProfile(candidate.ProfileKey, [.. firms.Where(f => f.ProfileKey == candidate.ProfileKey || f.SameAs == candidate.ProfileKey).Select(f => f.Name)]);

    /// <summary>A firm as a source record: an organisation (record type Entity, as the vendor's) carrying its names alone.</summary>
    public static SourceProfile FirmProfile(string profileKey, IReadOnlyList<string> names) =>
        new(profileKey, Gender: null, names, DatesOfBirth: [], Citizenship: [], AddressCountries: [], Categories: [], Keywords: [], Roles: [],
            Relationships: [], OfficialList: null, Findings: [], Sources: [], RecordType: EntityRecordType);

    /// <summary>The record type of an organisation, as the vendor's export writes it.</summary>
    public const string EntityRecordType = "Entity";

    private static List<string> Names(PagePerson p) =>
        [.. new[] { p.Name }.Concat(p.Forms).Where(f => f.Length > 0 && f.IndexOfAny(MaskCharacters) < 0).Distinct(StringComparer.Ordinal)];
}

/// <summary>
/// The page version a Case revision used, kept with the Case's input files (Runtime Query half, never on the page record):
/// one file per page, 網頁_&lt;pageId&gt;.json, holding the page record as read. A re-analysis of the stored input reads the same
/// text and persons; a page fetched again is used only when a new analysis names it again.
/// </summary>
public static class PageSnapshots
{
    private const string Prefix = "網頁_", FoundPrefix = "搜尋網頁_", Extension = ".json";

    public static string FileName(string pageId) => Prefix + pageId + Extension;

    /// <summary>A page the grounding search found, pinned by its SEARCH_WEB job: 搜尋網頁_&lt;pageId&gt;.json, read as a received
    /// page whose persons are screened with retrieval mode SOURCE_SEARCH.</summary>
    public static string FoundFileName(string pageId) => FoundPrefix + pageId + Extension;

    /// <summary>Either kind of page snapshot (<see cref="FileName"/>, <see cref="FoundFileName"/>).</summary>
    public static bool IsFile(string name) => IsFile(name, Prefix) || IsFound(name);

    public static bool IsFound(string name) => IsFile(name, FoundPrefix);

    /// <summary>The received page's file name of the same page as a found page's file (<see cref="IsFound"/>): where a Case holds
    /// both, the page is read once, as received.</summary>
    public static string ReceivedFileName(string foundName) => Prefix + ProfileFileNames.LastSegment(foundName)[FoundPrefix.Length..];

    private static bool IsFile(string name, string prefix) =>
        ProfileFileNames.LastSegment(name) is var n && n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>The page as read, without the job that fetched it (its ids mean something only on the host that ran it), so
    /// the same reading pins the same file whichever host read it.</summary>
    public static string Write(PageRecord page) => JsonSerializer.Serialize(page with { JobId = null, BatchId = null }, CaseJson.Options);

    public static PageRecord Read(string json) =>
        JsonSerializer.Deserialize<PageRecord>(json, CaseJson.Options) is { Status: PageStatus.Read, Text: not null } page
            ? page : throw new JsonException("Not a page read with its text");

    /// <summary>SHA-256 of the main text (UTF-8), upper-case hex: the version of the text, whatever else of the body changed.</summary>
    public static string TextHash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
