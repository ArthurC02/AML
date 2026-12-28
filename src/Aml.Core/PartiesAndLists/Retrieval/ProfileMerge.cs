using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PartiesAndLists.Retrieval;

public sealed record MergeEdge(ProfileKey A, ProfileKey B, string Basis, string? IdentificationKey = null, string? Conflict = null);

public sealed record MergedProfile(IReadOnlyList<ProfileKey> ProfileKeys, IReadOnlyList<MergeEdge> Edges);

public sealed record MergeResult(IReadOnlyList<MergedProfile> Groups, IReadOnlyList<MergeEdge> Rejected);

public static class ProfileMerge
{
    public const string SharedDocument = "SHARED_DOCUMENT_KEY";
    public const string SourceLink = "RECORDED_SOURCE_LINK";
    public const string OversizedGroup = "OVERSIZED_GROUP";
    public const string GenderConflict = "MERGE_GENDER_CONFLICT";
    public const string DobConflict = "MERGE_DOB_CONFLICT";

    private const int MaxGroupSize = 10;

    private static readonly HashSet<string> SameAs = new(StringComparer.OrdinalIgnoreCase) { "Same As", "Duplicate", "Duplicate Of", "Alias Profile", "同一人" };

    public static MergeResult Resolve(IEnumerable<SourceProfile> profiles)
    {
        var byKey = profiles.GroupBy(p => p.ProfileKey).ToDictionary(g => g.Key, g => g.Last());
        var list = byKey.Values.OrderBy(p => p.ProfileKey).ToList();
        var links = IdentificationLinks(list).Concat(SourceLinks(list, byKey)).Where(l => l.Holders.Count > 1).ToList();

        var components = Components(list.ConvertAll(p => p.ProfileKey), links.Select(l => l.Holders)).Where(m => m.Count > 1).ToList();
        var refused = components.Select(m => (Members: m, Reason: Refusal(m, byKey))).Where(x => x.Reason is not null)
            .SelectMany(x => x.Members.Select(k => (Key: k, Reason: x.Reason!)))
            .ToDictionary(x => x.Key, x => x.Reason);

        var star = links.SelectMany(l => l.Edges()).ToList();
        var edges = star.Where(e => !refused.ContainsKey(e.A)).ToList();
        var rejected = star.Where(e => refused.ContainsKey(e.A)).Select(e => e with { Conflict = refused[e.A] }).ToList();

        var groups = components.Where(m => !refused.ContainsKey(m[0]))
            .Select(m => new MergedProfile(m, edges.Where(e => m.Contains(e.A)).ToList()))
            .ToList();
        return new MergeResult(groups, rejected);
    }

    private sealed record Link(string Basis, string? IdentificationKey, List<ProfileKey> Holders)
    {
        public IEnumerable<MergeEdge> Edges() => Holders.Skip(1).Select(other => new MergeEdge(Holders[0], other, Basis, IdentificationKey));
    }

    private static IEnumerable<Link> IdentificationLinks(List<SourceProfile> list) => list
        .SelectMany(p => (p.Identifications ?? []).Where(d => d.IdentificationType.IsPersonUnique || d.IdentificationType.IsEntity).Select(d => (Key: d.IdentificationKey(), p.ProfileKey)))
        .Where(x => x.Key is not null).Distinct()
        .GroupBy(x => x.Key!, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => new Link(SharedDocument, g.Key, g.Select(x => x.ProfileKey).Order().ToList()));

    private static IEnumerable<Link> SourceLinks(List<SourceProfile> list, Dictionary<ProfileKey, SourceProfile> byKey) => list
        .SelectMany(p => p.Relationships.Where(r => SameAs.Contains(r.Relation.Trim())).Select(r => ProfileKey.Of(r.ProfileId))
            .Where(other => other != p.ProfileKey && byKey.ContainsKey(other))
            .Select(other => p.ProfileKey.CompareTo(other) < 0 ? (A: p.ProfileKey, B: other) : (A: other, B: p.ProfileKey)))
        .Distinct().OrderBy(x => x.A).ThenBy(x => x.B)
        .Select(x => new Link(SourceLink, null, [x.A, x.B]));

    private static string? Refusal(List<ProfileKey> group, Dictionary<ProfileKey, SourceProfile> byKey)
    {
        if (group.Count > MaxGroupSize) return OversizedGroup;
        var pairs = group.SelectMany((a, i) => group.Skip(i + 1), (a, b) => (A: a, B: b));
        var conflicts = from pair in pairs
                        let conflict = Conflict(byKey[pair.A], byKey[pair.B])
                        where conflict is not null
                        select $"{conflict}({pair.A},{pair.B})";
        return conflicts.FirstOrDefault();
    }

    private static List<List<ProfileKey>> Components(List<ProfileKey> keys, IEnumerable<List<ProfileKey>> links)
    {
        var parent = keys.ToDictionary(k => k, k => k);
        ProfileKey Find(ProfileKey k)
        {
            while (parent[k] != k) k = parent[k] = parent[parent[k]];
            return k;
        }
        foreach (var (first, other) in links.SelectMany(link => link.Skip(1), (link, other) => (link[0], other))) parent[Find(other)] = Find(first);
        return [.. keys.GroupBy(Find).Select(g => g.ToList())];
    }

    private static string? Conflict(SourceProfile x, SourceProfile y)
    {
        if (x.Gender is { } g && y.Gender is { } h && g != h) return GenderConflict;
        return x.DatesOfBirth.Count > 0 && y.DatesOfBirth.Count > 0 && !x.DatesOfBirth.Any(d => y.DatesOfBirth.Any(d.AgreesWith)) ? DobConflict : null;
    }
}
