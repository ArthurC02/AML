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
    [property: Description("找到的途徑：DOCUMENT（同一可比對證件）、EXACT_ALIAS（姓名鍵相同）或 READING（整個姓名讀音相同）")] string Route,
    [property: Description("檢索方式：INDEX_SEARCH（系統搜尋名單資料庫）")] RetrievalMode Mode = RetrievalMode.IndexSearch);

/// <summary>The candidates the list search gave a Case, and the list database version it searched.</summary>
public sealed record ListSearchSnapshot(
    [property: Description("搜尋時的名單資料庫版本")] long ListVersion,
    [property: Description("候選名單，依途徑（DOCUMENT、EXACT_ALIAS、READING）、姓名、名單鍵排序")] IReadOnlyList<RetrievedProfile> Candidates);

/// <summary>
/// The list search a Case asked for (searchList), kept with the Case's input files like a received page
/// (<see cref="PageSnapshots"/>): one file, 名單搜尋.json, holding the candidates found at request time. A re-analysis of
/// the stored input screens the same candidates, whatever the list database holds since.
/// </summary>
public static class ListSearch
{
    public const string FileName = "名單搜尋.json";

    // ponytail: 100 candidates per Case is a judgement call pending real list volumes; the rest are listed as not evaluated.
    public const int MaxCandidates = 100;

    public static bool IsFile(string name) => string.Equals(Path.GetFileName(name), FileName, StringComparison.OrdinalIgnoreCase);

    public static ListSearchSnapshot Of(long listVersion, IEnumerable<RetrievedCandidate> candidates) =>
        new(listVersion, [.. candidates.Select(c => new RetrievedProfile(c.ProfileId, c.ProfileKey, c.MatchedName, c.Route, c.Mode))]);

    public static string Write(ListSearchSnapshot snapshot) => JsonSerializer.Serialize(snapshot, CaseJson.Options);

    public static ListSearchSnapshot Read(string json) =>
        JsonSerializer.Deserialize<ListSearchSnapshot>(json, CaseJson.Options) is { Candidates: not null } snapshot
            ? snapshot : throw new JsonException("Not a list search snapshot");
}
