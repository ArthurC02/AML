using Aml.Core.PublicTextReading.Pages;

namespace Aml.Services.Ports;

public interface IFactStore
{
    Task AppendAsync(PageRecord page, DateTimeOffset readAt, CancellationToken ct);

    Task RemoveAsync(PageRecord page, DateTimeOffset removedAt, CancellationToken ct);
}
