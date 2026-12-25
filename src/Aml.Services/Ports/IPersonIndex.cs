using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IPersonIndex
{
    Task<FoundPages> FindAsync(IReadOnlyList<string> keys, IReadOnlyCollection<DocumentSource> sources, CancellationToken ct);
}

public sealed record FoundPages(IReadOnlyList<DocumentId> Documents, bool Whole, DateTimeOffset ReadAt, JudgmentCoverage? Judgments);

public sealed class PersonIndexUnavailableException(Exception inner) : Exception("The index of names could not be read.", inner);
