using Aml.Core.PartiesAndLists.Retrieval.Terms;

namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

/// <summary>Each alias once, in the order first posted, none of a Profile a tier already holds.</summary>
internal ref struct ReachedAliases
{
    private readonly Span<bool> _seen;
    private readonly Span<int> _reached;
    private readonly HashSet<int> _tiered;
    private readonly AliasProfiles _profiles;

    public ReachedAliases(Span<bool> seen, Span<int> reached, HashSet<int> tiered, AliasProfiles profiles)
    {
        _seen = seen;
        _reached = reached;
        _tiered = tiered;
        _profiles = profiles;
    }

    public int Count { get; private set; }

    public void Add(TermPostings postings, IReadOnlyList<int> ids)
    {
        foreach (var id in ids) AddPosting(postings.AliasesWith(id));
    }

    private void AddPosting(ReadOnlySpan<int> aliases)
    {
        foreach (var at in aliases) Add(at);
    }

    private void Add(int at)
    {
        if (_seen[at] || _tiered.Contains(_profiles.ProfileOf(at))) return;
        _seen[at] = true;
        _reached[Count++] = at;
    }
}
