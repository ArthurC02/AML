using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Aml.Core.SharedKernel;
using Aml.Infra.Net;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageReadingsWireTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    [Fact]
    public async Task On_the_wire_no_trace_context_leaves_with_an_activity_current()
    {
        var ct = TestContext.Current.CancellationToken;
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var port = ((IPEndPoint)server.LocalEndpoint).Port;
        var head = Task.Run(() => HeadAnsweredNotFoundAsync(server, ct), ct);
        using var source = new ActivitySource("platform-wire-test");
        using var listener = new StoppedActivities(source: null, keep: _ => false);
        using var activity = source.StartActivity("analysis")!;
        activity.SetBaggage("aml.case_id", "c-1");
        activity.TraceStateString = "aml=c-1";
        using var http = new HttpClient(ServiceHandler.Create()) { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

        await Assert.ThrowsAsync<PlatformRequestRejectedException>(() =>
            new PlatformDocuments(new(http, Timeout, TimeProvider.System), PlatformStub.KnownCode).SubmitAsync(["https://news.example.test/a"], ct));

        var sent = (await head).ToLowerInvariant();
        Assert.StartsWith("post /v1/documents http/1.1", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("traceparent", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("tracestate", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("baggage", sent, StringComparison.Ordinal);
        Assert.DoesNotContain("c-1", sent, StringComparison.Ordinal);
    }

    private static async Task<string> HeadAnsweredNotFoundAsync(TcpListener server, CancellationToken ct)
    {
        using var socket = await server.AcceptTcpClientAsync(ct);
        var stream = socket.GetStream();
        var read = new List<byte>();
        var buffer = new byte[4096];
        for (var n = -1; n != 0 && !Encoding.ASCII.GetString([.. read]).Contains("\r\n\r\n", StringComparison.Ordinal);)
            read.AddRange(buffer.AsSpan(0, n = await stream.ReadAsync(buffer, ct)).ToArray());
        await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
        return Encoding.ASCII.GetString([.. read]);
    }
}
