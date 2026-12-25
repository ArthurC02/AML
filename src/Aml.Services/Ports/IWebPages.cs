using Aml.Core.PublicTextReading.Documents;

namespace Aml.Services.Ports;

public interface IWebPages
{
    Task<PageFetch> FetchAsync(Uri url, CancellationToken ct);
}
