using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IPersonIndex
{
    /// <summary>The documents of the sources a person of one of the keys was read on, each once.</summary>
    /// <exception cref="PersonIndexUnavailableException"/>
    Task<FoundPages> FindAsync(IReadOnlyList<string> keys, IReadOnlyCollection<DocumentSource> sources, CancellationToken ct);
}

/// <param name="Whole">False when part of the index could not be read, so that a document of the keys may be missing.</param>
/// <param name="ReadAt">When the read of the index began: a document stored since may be missing.</param>
/// <param name="Judgments">As stored before that read, so it never claims a judgment the index was read too early for.</param>
public sealed record FoundPages(IReadOnlyList<PageId> Pages, bool Whole, DateTimeOffset ReadAt, JudgmentCoverage? Judgments);

public sealed class PersonIndexUnavailableException(Exception inner) : Exception("The index of names could not be read.", inner);
