using Aml.Core.PublicTextReading.Documents;

namespace Aml.Services.Ports;

public interface IFactStore
{
    Task AppendAsync(DocumentRecord document, DateTimeOffset readAt, CancellationToken ct);

    Task RemoveAsync(DocumentRecord document, DateTimeOffset removedAt, CancellationToken ct);
}
