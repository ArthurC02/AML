using System.Net;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using Aml.Services.Cases.Intake;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentPinning))]
public class DocumentPinningTests
{
    private const string Url = "https://news.example.test/case/7";
    private static readonly string Id = DocumentId.Of(Url).ToString();
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);

    private static PlatformDocuments Client(PlatformStub platform) =>
        new(new(PlatformStub.Client(platform), TimeSpan.FromSeconds(120), new ManualTimeProvider(T0)), PlatformStub.KnownCode);

    [Fact]
    public async Task A_platform_failing_while_pinning_pins_nothing_and_refuses_only_what_is_no_page_id()
    {
        var platform = PlatformStub.Replying(HttpStatusCode.ServiceUnavailable);

        var (files, refused) = await Client(platform).PinAsync([Id, new string('f', 64)], TestContext.Current.CancellationToken);
        var (none, broken) = await Client(platform).PinAsync([Id, "QZMARK7"], TestContext.Current.CancellationToken);

        Assert.Empty(files!);
        Assert.Null(refused);
        Assert.Null(none);
        Assert.Equal(new UnusableDocument("QZMARK7", "NOT_FOUND", null), Assert.Single(broken!.Unusable));
        Assert.Empty(broken.NotReady);
    }

    [Fact]
    public async Task A_platform_that_refuses_the_request_while_pinning_fails_loudly() =>
        await Assert.ThrowsAsync<PlatformRequestRejectedException>(() => Client(PlatformStub.Replying(HttpStatusCode.BadRequest)).PinAsync([Id], TestContext.Current.CancellationToken));
}
