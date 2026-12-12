using Aml.Core.PublicTextReading.Pages;

namespace Aml.Services.Ports;

public interface IPublicPages
{
    /// <summary>One URL's page fetched and its text read, or the problem that refused or failed it.</summary>
    Task<PageFetch> FetchAsync(Uri url, CancellationToken ct);
}
