using System.Diagnostics;
using System.Net;
using System.Text;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>
/// The bank side's client of readText (platform-contract.md) on a real socket: no trace context leaves with an activity
/// current.
/// </summary>
[Integration(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageReadingsWireTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    /// <summary>The bytes the composed handler writes to the wire, with a sampled activity and baggage current: a loopback
    /// listener reads the request head as sent; no traceparent, tracestate or baggage is in it.</summary>
    [Fact]
    public async Task On_the_wire_no_trace_context_leaves_with_an_activity_current()
    {
        var ct = TestContext.Current.CancellationToken;
        var server = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        server.Start();
        try
        {
            var port = ((IPEndPoint)server.LocalEndpoint).Port;
            var head = Task.Run(async () =>
            {
                using var socket = await server.AcceptTcpClientAsync(ct);
                var stream = socket.GetStream();
                var read = new List<byte>();
                var buffer = new byte[4096];
                for (var n = -1; n != 0 && !Encoding.ASCII.GetString([.. read]).Contains("\r\n\r\n", StringComparison.Ordinal);)
                    read.AddRange(buffer.AsSpan(0, n = await stream.ReadAsync(buffer, ct)).ToArray());
                await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
                return Encoding.ASCII.GetString([.. read]);
            }, ct);
            using var source = new ActivitySource("platform-wire-test");
            using var listener = new StoppedActivities(source: null, keep: _ => false); // every source, HttpClient's own included
            using var activity = source.StartActivity("analysis")!;
            activity.SetBaggage("aml.case_id", "c-1");
            activity.TraceStateString = "aml=c-1";
            using var http = new HttpClient(PlatformNewsStageReadings.Handler()) { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

            Assert.Null(await new PlatformDocuments(http, Timeout, TimeProvider.System, PlatformStub.KnownCode).GetAsync(Aml.Core.PublicTextReading.Pages.PageId.Parse(new string('a', 64)), ct));

            var sent = (await head).ToLowerInvariant();
            Assert.StartsWith($"get /v1/documents/{new string('a', 64)} http/1.1", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("traceparent", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("tracestate", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("baggage", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("c-1", sent, StringComparison.Ordinal);
        }
        finally
        {
            server.Stop();
        }
    }
}
