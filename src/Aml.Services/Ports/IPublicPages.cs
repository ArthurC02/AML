using Aml.Core.PublicTextReading.Pages;

namespace Aml.Services.Ports;

public interface IPublicPages
{
    Task<PageFetch> FetchAsync(Uri url, CancellationToken ct);
}
