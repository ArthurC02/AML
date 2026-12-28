using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Retrieval.Aliases;

internal sealed class ReachedAliases(AliasProfiles profiles, HashSet<int> tiered) : IDisposable
{
    private readonly PooledArray<bool> _seen = new(profiles.Aliases.Length, clear: true);

    public PooledArray<int> Aliases { get; } = new(profiles.Aliases.Length);

    public int Count { get; private set; }

    public void Add(TermPostings postings, IReadOnlyList<int> ids)
    {
        foreach (var id in ids) AddPosting(postings.AliasesWith(id));
    }

    private void AddPosting(ReadOnlySpan<int> aliases)
    {
        var seen = _seen.Span;
        var reached = Aliases.Span;
        foreach (var at in aliases) Add(at, seen, reached);
    }

    private void Add(int at, Span<bool> seen, Span<int> reached)
    {
        if (seen[at] || tiered.Contains(profiles.ProfileOf(at))) return;
        seen[at] = true;
        reached[Count++] = at;
    }

    public void Dispose()
    {
        _seen.Dispose();
        Aliases.Dispose();
    }
}
