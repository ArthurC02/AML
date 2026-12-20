using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Core.PartiesAndLists.Retrieval;

public sealed record MergeEdge(ProfileKey A, ProfileKey B, string Basis, string? DocumentKey = null, string? Conflict = null);

/// <summary>Each Profile keeps its own ID and sources; every merge edge is kept.</summary>
public sealed record MergedProfile(IReadOnlyList<ProfileId> ProfileIds, IReadOnlyList<ProfileKey> ProfileKeys, IReadOnlyList<MergeEdge> Edges)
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

    /// <summary>The same for any input order; a ProfileKey given twice keeps its last Profile, as the list index does.</summary>
    public static MergeResult Resolve(IEnumerable<SourceProfile> profiles)
    {
        var byKey = new Dictionary<ProfileKey, SourceProfile>();
        foreach (var p in profiles) byKey[p.ProfileKey] = p;
        var list = byKey.Values.OrderBy(p => p.ProfileKey).ToList();
        var links = DocumentLinks(list).Concat(SourceLinks(list, byKey)).Where(l => l.Holders.Count > 1).ToList();

        var components = Components(list.Select(p => p.ProfileKey), links.Select(l => l.Holders)).Where(m => m.Count > 1).ToList();
        var refused = components.Select(m => (Members: m, Reason: Refusal(m, byKey))).Where(x => x.Reason is not null)
            .SelectMany(x => x.Members.Select(k => (Key: k, Reason: x.Reason!)))
            .ToDictionary(x => x.Key, x => x.Reason);

        var star = links.SelectMany(l => l.Edges()).ToList();
        var edges = star.Where(e => !refused.ContainsKey(e.A)).ToList();
        var rejected = star.Where(e => refused.ContainsKey(e.A)).Select(e => e with { Conflict = refused[e.A] }).ToList();

        var groups = components.Where(m => !refused.ContainsKey(m[0]))
            .Select(m => new MergedProfile(m.Select(k => k.Id).ToList(), m, edges.Where(e => m.Contains(e.A)).ToList()))
            .ToList();
        return new MergeResult(groups, rejected);
    }

    /// <summary>Holders in key order; every edge runs from the first holder.</summary>
    private sealed record Link(string Basis, string? DocumentKey, List<ProfileKey> Holders)
    {
        public IEnumerable<MergeEdge> Edges() => Holders.Skip(1).Select(other => new MergeEdge(Holders[0], other, Basis, DocumentKey));
    }

    private static IEnumerable<Link> DocumentLinks(List<SourceProfile> list) => list
        .SelectMany(p => (p.Documents ?? []).Where(d => IsRecognisedType(d.DocumentType)).Select(d => (Key: d.DocumentKey(), p.ProfileKey)))
        .Where(x => x.Key is not null).Distinct()
        .GroupBy(x => x.Key!, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => new Link(SharedDocument, g.Key, g.Select(x => x.ProfileKey).Order().ToList()));

    private static IEnumerable<Link> SourceLinks(List<SourceProfile> list, Dictionary<ProfileKey, SourceProfile> byKey) => list
        .SelectMany(p => p.Relationships.Where(r => SameAs.Contains(r.Relation.Trim())).Select(r => ProfileKey.Of(r.ProfileId))
            .Where(other => other != p.ProfileKey && byKey.ContainsKey(other))
            .Select(other => p.ProfileKey.CompareTo(other) < 0 ? (A: p.ProfileKey, B: other) : (A: other, B: p.ProfileKey)))
        .Distinct().OrderBy(x => x.A).ThenBy(x => x.B)
        .Select(x => new Link(SourceLink, null, [x.A, x.B]));

    // ponytail: every pair is compared, quadratic; MaxGroupSize, checked first, bounds it at 45 pairs.
    private static string? Refusal(List<ProfileKey> group, Dictionary<ProfileKey, SourceProfile> byKey) =>
        group.Count > MaxGroupSize ? OversizedGroup
        : Pairs(group).Select(pair => Conflict(byKey[pair.A], byKey[pair.B]) is { } c ? $"{c}({pair.A},{pair.B})" : null).FirstOrDefault(r => r is not null);

    private static IEnumerable<(ProfileKey A, ProfileKey B)> Pairs(List<ProfileKey> group) =>
        group.SelectMany((a, i) => group.Skip(i + 1), (a, b) => (a, b));

    // Union-find, union by size; the sets in key order, ordered by their first key.
    private static List<List<ProfileKey>> Components(IEnumerable<ProfileKey> keys, IEnumerable<List<ProfileKey>> links)
    {
        var all = keys.Order().ToList();
        var parent = all.ToDictionary(k => k, k => k);
        var size = all.ToDictionary(k => k, _ => 1);
        ProfileKey Find(ProfileKey k)
        {
            while (parent[k] != k) k = parent[k] = parent[parent[k]];
            return k;
        }
        void Union(ProfileKey a, ProfileKey b)
        {
            var (ra, rb) = (Find(a), Find(b));
            if (ra == rb) return;
            if (size[ra] < size[rb]) (ra, rb) = (rb, ra);
            parent[rb] = ra;
            size[ra] += size[rb];
        }
        foreach (var (first, other) in links.SelectMany(link => link.Skip(1), (link, other) => (link[0], other))) Union(first, other);
        return [.. all.GroupBy(Find).Select(g => g.ToList())];
    }

    // A free-text type (a household card, a membership number) gives no key.
    private static bool IsRecognisedType(DocumentType type) => type.IsPersonUnique || type.IsEntity;

    private static string? Conflict(SourceProfile x, SourceProfile y) =>
        x.Gender is { } g && y.Gender is { } h && g != h ? GenderConflict
        : x.DatesOfBirth.Count > 0 && y.DatesOfBirth.Count > 0 && !x.DatesOfBirth.Any(d => y.DatesOfBirth.Any(d.AgreesWith)) ? DobConflict
        : null;
}
