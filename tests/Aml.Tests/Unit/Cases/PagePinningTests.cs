using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// A Case's pages pinned through the platform's getDocuments (platform-contract.md). The client itself:
/// Unit/PublicTextReading/PlatformDocumentsTests.
/// </summary>
[Unit(typeof(PagePinning))]
public class PagePinningTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly string PageId = PageUrl.PageId(Url);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static PlatformDocuments Client(PlatformStub platform, Action<string, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    // A Case naming two pages, the platform failing: the pinning fails as a whole (PLATFORM_UNAVAILABLE), after one request.
    [Fact]
    public async Task A_platform_failing_while_pinning_pins_nothing()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => Client(platform).PinAsync([PageId, new string('f', 64)], TestContext.Current.CancellationToken));

        Assert.Equal(["/v1/documents/lookup"], platform.Sent.Select(s => s.Request.RequestUri!.AbsolutePath));
    }
}
