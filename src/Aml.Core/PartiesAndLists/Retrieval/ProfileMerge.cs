using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists.Retrieval;

public sealed record MergeEdge(string A, string B, string Basis, string? DocumentKey = null, string? Conflict = null);

/// <summary>Each Profile keeps its own ID and sources; every merge edge is kept.</summary>
public sealed record MergedProfile(IReadOnlyList<string> ProfileIds, IReadOnlyList<string> ProfileKeys, IReadOnlyList<MergeEdge> Edges)
{
    public IReadOnlyList<string> Basis => Edges.Select(e => e.Basis).Distinct().Order(StringComparer.Ordinal).ToList();
}

public sealed record MergeResult(IReadOnlyList<MergedProfile> Groups, IReadOnlyList<MergeEdge> Rejected);

/// <summary>Never per Case; name similarity alone never merges; a contradicting group's links are left for a person to resolve.</summary>
public static class ProfileMerge
{
    public const string SharedDocument = "SHARED_DOCUMENT_KEY";
    public const string SourceLink = "RECORDED_SOURCE_LINK";
    public const string OversizedGroup = "OVERSIZED_GROUP";
    public const string GenderConflict = "MERGE_GENDER_CONFLICT";
    public const string DobConflict = "MERGE_DOB_CONFLICT";

    // ponytail: a judgement call; revisit with real list volumes.
    private const int MaxGroupSize = 10;

    // ponytail: relation labels that record "this is the same person" in the exports seen so far; extend with new sources.
    private static readonly HashSet<string> SameAs = new(StringComparer.OrdinalIgnoreCase) { "Same As", "Duplicate", "Duplicate Of", "Alias Profile", "同一人" };

    public static IReadOnlyList<MergedProfile> Group(IEnumerable<SourceProfile> profiles) => Resolve(profiles).Groups;

    /// <summary>The same for any input order; a ProfileKey given twice keeps its last Profile, as the list index does.</summary>
    public static MergeResult Resolve(IEnumerable<SourceProfile> profiles)
    {
        var byKey = new Dictionary<string, SourceProfile>(StringComparer.Ordinal);
        foreach (var p in profiles) byKey[p.ProfileKey] = p;
        var list = byKey.Values.OrderBy(p => p.ProfileKey, StringComparer.Ordinal).ToList();

        var documentLinks = list
            .SelectMany(p => (p.Documents ?? []).Where(d => IsRecognisedType(d.DocumentType)).Select(d => (Key: d.DocumentKey(), p.ProfileKey)))
            .Where(x => x.Key is not null).Distinct()
            .GroupBy(x => x.Key!, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (Basis: SharedDocument, DocumentKey: (string?)g.Key, Holders: g.Select(x => x.ProfileKey).Order(StringComparer.Ordinal).ToList()));
        var sourceLinks = list
            .SelectMany(p => p.Relationships.Where(r => SameAs.Contains(r.Relation.Trim())).Select(r => ProfileKeys.KeyOf(r.ProfileId))
                .Where(other => other != p.ProfileKey && byKey.ContainsKey(other))
                .Select(other => string.CompareOrdinal(p.ProfileKey, other) < 0 ? (A: p.ProfileKey, B: other) : (A: other, B: p.ProfileKey)))
            .Distinct().OrderBy(x => x.A, StringComparer.Ordinal).ThenBy(x => x.B, StringComparer.Ordinal)
            .Select(x => (Basis: SourceLink, DocumentKey: (string?)null, Holders: new List<string> { x.A, x.B }));
        var links = documentLinks.Concat(sourceLinks).Where(l => l.Holders.Count > 1).ToList();

        var components = Components(list.Select(p => p.ProfileKey), links.Select(l => l.Holders)).Where(m => m.Count > 1).ToList();
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (m, reason) in components.Select(m => (m, Refusal(m, byKey))).Where(x => x.Item2 is not null))
            foreach (var k in m) refused[k] = reason!;

        var (edges, rejected) = (new List<MergeEdge>(), new List<MergeEdge>());
        foreach (var (basis, documentKey, holders) in links)
        {
            var star = holders.Skip(1).Select(other => new MergeEdge(holders[0], other, basis, documentKey));
            if (refused.TryGetValue(holders[0], out var reason)) rejected.AddRange(star.Select(e => e with { Conflict = reason }));
            else edges.AddRange(star);
        }

        var groups = components.Where(m => !refused.ContainsKey(m[0]))
            .Select(m => new MergedProfile(m.Select(ProfileKeys.IdOf).ToList(), m, edges.Where(e => m.Contains(e.A)).ToList()))
            .ToList();
        return new MergeResult(groups, rejected);
    }

    private static string? Refusal(List<string> group, Dictionary<string, SourceProfile> byKey)
    {
        if (group.Count > MaxGroupSize) return OversizedGroup;
        // ponytail: every pair is compared, quadratic; MaxGroupSize, checked first, bounds it at 45 pairs.
        foreach (var (a, b) in Pairs(group))
            if (Conflict(byKey[a], byKey[b]) is { } c) return $"{c}({a},{b})";
        return null;
    }

    private static IEnumerable<(string A, string B)> Pairs(List<string> group) =>
        group.SelectMany((a, i) => group.Skip(i + 1), (a, b) => (a, b));

    // Union-find, union by size; the sets in key order, ordered by their first key.
    private static List<List<string>> Components(IEnumerable<string> keys, IEnumerable<List<string>> links)
    {
        var all = keys.Order(StringComparer.Ordinal).ToList();
        var parent = all.ToDictionary(k => k, k => k, StringComparer.Ordinal);
        var size = all.ToDictionary(k => k, _ => 1, StringComparer.Ordinal);
        string Find(string k)
        {
            while (parent[k] != k) k = parent[k] = parent[parent[k]];
            return k;
        }
        void Union(string a, string b)
        {
            var (ra, rb) = (Find(a), Find(b));
            if (ra == rb) return;
            if (size[ra] < size[rb]) (ra, rb) = (rb, ra);
            parent[rb] = ra;
            size[ra] += size[rb];
        }
        foreach (var link in links)
            foreach (var other in link.Skip(1)) Union(link[0], other);
        return [.. all.GroupBy(Find).Select(g => g.ToList())];
    }

    // A free-text type (a household card, a membership number) gives no key.
    private static bool IsRecognisedType(DocumentType type) => type.IsPersonUnique || type.IsEntity;

    private static string? Conflict(SourceProfile x, SourceProfile y) =>
        x.Gender is { } g && y.Gender is { } h && g != h ? GenderConflict
        : x.DatesOfBirth.Count > 0 && y.DatesOfBirth.Count > 0 && !x.DatesOfBirth.Any(d => y.DatesOfBirth.Any(d.AgreesWith)) ? DobConflict
        : null;
}
