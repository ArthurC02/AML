using System.ComponentModel;
using System.Text.Json;
using Aml.Core.Retrieval;
using Aml.Core.Shared;

namespace Aml.Core.Cases;

/// <summary>One Profile the list search made a candidate of the Case, and how it was found.</summary>
public sealed record RetrievedProfile(
    [property: Description("名單編號（不含 DJ: 前綴）")] string ProfileId,
    [property: Description("名單鍵（DJ:<名單編號>）")] string ProfileKey,
    [property: Description("找到此名單的姓名（DOCUMENT 時為名單的第一個姓名）")][property: Sensitivity(Sensitivity.Personal)] string MatchedName,
    [property: Description("找到的途徑：DOCUMENT（同一可比對證件）、EXACT_ALIAS（姓名鍵相同）、READING（整個姓名讀音相同）或 ORG_STEM（受檢對象是法人：組織記錄的名稱主體相同，去除分支機構與一個公司類型後）")] string Route,
    [property: Description("檢索方式：INDEX_SEARCH（系統搜尋名單資料庫）")] RetrievalMode Mode = RetrievalMode.IndexSearch,
    [property: Description("此途徑的結果達上限被截斷（ORG_STEM 最多 100 筆，其餘未列出）時為 true")] bool Truncated = false);

/// <summary>The candidates the list search gave a Case, and the list database version it searched.</summary>
public sealed record ListSearchSnapshot(
    [property: Description("搜尋時的名單資料庫版本")] long ListVersion,
    [property: Description("候選名單，依途徑（DOCUMENT、EXACT_ALIAS、READING、ORG_STEM）、姓名、名單鍵排序")] IReadOnlyList<RetrievedProfile> Candidates);

/// <summary>
/// The list search a Case asked for (searchList), kept with the Case's input files like a received page
/// (<see cref="PageSnapshots"/>): one file, 名單搜尋.json, holding the candidates found at request time. A re-analysis of
/// the stored input screens the same candidates, whatever the list database holds since.
/// </summary>
public static class ListSearch
{
    public const string FileName = "名單搜尋.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The candidates of <paramref name="subject"/> in <paramref name="index"/>: by its documents
    /// (<see cref="Identity.IdentityDecisionPolicy.SearchDocuments"/>) and names, and, for a subject that is not a natural
    /// person, by organisation name stem (identity-adjudication.md#the-list-search-of-a-case).</summary>
    public static IReadOnlyList<RetrievedCandidate> Candidates(ProfileIndex index, Subjects.ScreenedSubject subject) =>
        index.Candidates(subject.Names, Identity.IdentityDecisionPolicy.SearchDocuments(subject), organisations: subject.IsEntity);

    public static ListSearchSnapshot Of(long listVersion, IEnumerable<RetrievedCandidate> candidates) =>
        new(listVersion, [.. candidates.Select(c => new RetrievedProfile(c.ProfileId, c.ProfileKey, c.MatchedName, c.Route, c.Mode, c.Truncated))]);

    public static string Write(ListSearchSnapshot snapshot) => JsonSerializer.Serialize(snapshot, CaseJson.Options);

    public static ListSearchSnapshot Read(string json) =>
        JsonSerializer.Deserialize<ListSearchSnapshot>(json, CaseJson.Options) is { Candidates: not null } snapshot
            ? snapshot : throw new JsonException("Not a list search snapshot");
}
