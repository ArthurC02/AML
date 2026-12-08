using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Retrieval;

/// <summary>One merge decision: the Profile pair, its basis, the document key behind it and, when refused, why.</summary>
public sealed record MergeEdge(string A, string B, string Basis, string? DocumentKey = null, string? Conflict = null);

/// <summary>A set of Profiles describing the same person. Each keeps its own ID and sources; every merge edge is kept.</summary>
public sealed record MergedProfile(IReadOnlyList<string> ProfileIds, IReadOnlyList<string> ProfileKeys, IReadOnlyList<MergeEdge> Edges)
{
    public IReadOnlyList<string> Basis => Edges.Select(e => e.Basis).Distinct().Order(StringComparer.Ordinal).ToList();
}

/// <summary>Merged groups, and the merges refused because their would-be group holds a contradiction or is oversized.</summary>
public sealed record MergeResult(IReadOnlyList<MergedProfile> Groups, IReadOnlyList<MergeEdge> Rejected);

/// <summary>
/// Merges Profiles across IDs or sources when the list database is built, never per Case. A merge needs a shared direct
/// identifier (comparable document key) or a recorded source link; name similarity alone never merges. A would-be group
/// holding Profiles with contradicting DOBs or opposite genders, or more than ten Profiles, merges nothing; its links are
/// refused and recorded for a person to resolve.
/// </summary>
public static class ProfileMerge
{
    public const string SharedDocument = "SHARED_DOCUMENT_KEY";
    public const string SourceLink = "RECORDED_SOURCE_LINK";
    public const string OversizedGroup = "OVERSIZED_GROUP";

    // ponytail: group size and number length limits are judgement calls; revisit with real list volumes
    // (the number length limit: DocumentNumbers.MinComparableLength).
    private const int MaxGroupSize = 10;

    // ponytail: relation labels that record "this is the same person" in the exports seen so far; extend with new sources.
    private static readonly HashSet<string> SameAs = new(StringComparer.OrdinalIgnoreCase) { "Same As", "Duplicate", "Duplicate Of", "Alias Profile", "同一人" };

    public static IReadOnlyList<MergedProfile> Group(IEnumerable<SourceProfile> profiles) => Resolve(profiles).Groups;

    /// <summary>
    /// The groups, the same for any input order. The links (a shared document key, a recorded source link) join Profiles
    /// into would-be groups; a would-be group with a contradiction between any two members, or over ten members, merges
    /// nothing. A ProfileKey given twice keeps its last Profile, as the list index does.
    /// </summary>
    public static MergeResult Resolve(IEnumerable<SourceProfile> profiles)
    {
        var byKey = new Dictionary<string, SourceProfile>(StringComparer.Ordinal);
        foreach (var p in profiles) byKey[p.ProfileKey] = p;
        var list = byKey.Values.OrderBy(p => p.ProfileKey, StringComparer.Ordinal).ToList();

        // Every link once: a document key and its holders, a source link and its two ends, each in key order.
        var documentLinks = list
            .SelectMany(p => (p.Documents ?? []).Where(d => IsRecognisedType(d.Type)).Select(d => (Key: DocumentKeys.ComparableDocumentKey(d, person: false), p.ProfileKey)))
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

        // A would-be group with any contradiction, or too large to check, merges nothing: each of its links is refused
        // with the reason, for a person to resolve.
        var components = Components(list.Select(p => p.ProfileKey), links.Select(l => l.Holders)).Where(m => m.Count > 1).ToList();
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var m in components)
            if (Refusal(m, byKey) is { } reason)
                foreach (var k in m) refused[k] = reason;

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

    /// <summary>Why a would-be group (in key order) merges nothing: too large to check, or its first contradicting pair.</summary>
    private static string? Refusal(List<string> group, Dictionary<string, SourceProfile> byKey)
    {
        if (group.Count > MaxGroupSize) return OversizedGroup;
        // ponytail: every pair is compared, quadratic in the group size; MaxGroupSize, checked first, bounds it at 45 pairs.
        for (var i = 0; i < group.Count; i++)
            for (var j = i + 1; j < group.Count; j++)
                if (Conflict(byKey[group[i]], byKey[group[j]]) is { } c) return $"{c}({group[i]},{group[j]})";
        return null;
    }

    /// <summary>
    /// The connected sets of <paramref name="keys"/> under <paramref name="links"/> (each joins all its keys), each in key
    /// order, the sets ordered by their first key. Union-find, iterative, union by size.
    /// </summary>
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
        foreach (var link in links)
            foreach (var other in link.Skip(1))
            {
                var (ra, rb) = (Find(link[0]), Find(other));
                if (ra == rb) continue;
                if (size[ra] < size[rb]) (ra, rb) = (rb, ra);
                parent[rb] = ra;
                size[ra] += size[rb];
            }
        return [.. all.GroupBy(Find).Select(g => g.ToList())];
    }

    /// <summary>A type the readers recognise: one issued to one natural person, or an entity's registration or IMO number.
    /// A free-text type (a household card, a membership number) gives no key.</summary>
    private static bool IsRecognisedType(string? type) => DocumentNumbers.IsPersonUniqueType(type) || DocumentNumbers.IsEntityType(type);

    private static string? Conflict(SourceProfile x, SourceProfile y) =>
        x.Gender is { } g && y.Gender is { } h && g != h ? ReasonCodes.GenderConflict
        : x.DatesOfBirth.Count > 0 && y.DatesOfBirth.Count > 0 && !x.DatesOfBirth.Any(d => y.DatesOfBirth.Any(d.AgreesWith)) ? ReasonCodes.DobConflict
        : null;
}
