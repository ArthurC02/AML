using System.Net;
using System.Text;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PlatformDocuments))]
public class PlatformDocumentsBoundTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 1)]
    [InlineData(501, 2)]
    public async Task ReadUrls_sends_one_request_each_500_urls(int count, int requests)
    {
        string[] urls = [.. Enumerable.Range(1, count).Select(i => $"https://news.example.test/case/{i}")];
        var platform = new PlatformStub(r => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(Receipts([.. Asked(r, "urls").Select(Receipt)]), Encoding.UTF8, "application/json"),
        });

        var documents = await Client(platform).SubmitAsync(urls, transient: false, TestContext.Current.CancellationToken);

        Assert.Equal(urls, documents.Select(p => p.Url));
        Assert.Equal(requests, platform.Sent.Count);
    }

    private static PlatformStub Unknown() => new(r => Streamed([.. Asked(r, "documentIds").Select(id => Line(DocumentId.Parse(id))), End()]));

    private static DocumentId[] Ids(int count) => [.. Enumerable.Range(1, count).Select(Numbered)];

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(500, 0, 1)]
    [InlineData(501, 0, 2)]
    [InlineData(500, 30, 1)]
    public async Task GetDocuments_sends_one_request_each_500_document_ids(int count, int waitSeconds, int requests)
    {
        var ct = TestContext.Current.CancellationToken;
        var platform = Unknown();

        var documents = await Client(platform).GetAllAsync(Ids(count), TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct);

        Assert.Equal((count, requests), (documents.Count(p => p.Record is null), platform.Sent.Count));
    }

    [Theory]
    [InlineData(501, 30)]
    [InlineData(1, 1.5)]
    public async Task A_wait_is_asked_for_at_most_500_document_ids_in_whole_seconds(int count, double waitSeconds)
    {
        var ct = TestContext.Current.CancellationToken;
        var platform = Unknown();

        await Assert.ThrowsAsync<ArgumentException>(async () => await Client(platform).GetAllAsync(Ids(count), TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct));
        Assert.Empty(platform.Sent);
    }

    private sealed class Reading(LineStream lines, ManualTimeProvider clock, IAsyncEnumerator<SettledDocument> documents) : IAsyncDisposable
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;
        public ManualTimeProvider Clock => clock;
        public LineStream Lines => lines;
        public DocumentId Current => documents.Current.DocumentId;

        public static Reading Of(int documents, int waitSeconds)
        {
            var (lines, clock) = (new LineStream(), new ManualTimeProvider(T0));
            return new(lines, clock, Client(new StreamedAnswer(lines), clock).GetAllAsync(Ids(documents), TimeSpan.FromSeconds(waitSeconds), Ct).GetAsyncEnumerator(Ct));
        }

        public async Task GivenAsync(int document)
        {
            var next = documents.MoveNextAsync().AsTask();
            await lines.WriteAsync(Line(Numbered(document)));
            Assert.True(await next);
            Assert.Equal(Numbered(document), Current);
        }

        public async Task<Task<bool>> WaitingAsync()
        {
            var reads = lines.Reads;
            var next = documents.MoveNextAsync().AsTask();
            await lines.ReadingAsync(reads, Ct);
            return next;
        }

        public ValueTask DisposeAsync() => documents.DisposeAsync();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    public async Task No_line_for_the_idle_bound_is_unavailability(int waitSeconds)
    {
        await using var read = Reading.Of(documents: 2, waitSeconds);
        await read.GivenAsync(1);

        var next = await read.WaitingAsync();
        read.Clock.Advance(PlatformDocuments.IdleBound - TimeSpan.FromSeconds(1));
        Assert.False(next.IsCompleted);
        read.Clock.Advance(TimeSpan.FromSeconds(1));

        var e = await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
        Assert.Equal("The platform's answer was cut off or did not go on within its bounds.", e.Message);
    }

    [Fact]
    public async Task The_caller_s_time_on_a_document_does_not_count_against_the_idle_bound()
    {
        await using var read = Reading.Of(documents: 2, waitSeconds: 0);
        await read.GivenAsync(1);

        read.Clock.Advance(TimeSpan.FromSeconds(60));

        await read.GivenAsync(2);
    }

    [Fact]
    public async Task Heartbeats_yield_nothing_and_keep_the_read_alive()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var read = Reading.Of(documents: 2, waitSeconds: 120);
        await read.GivenAsync(1);

        var next = await read.WaitingAsync();
        for (var beat = 0; beat < 2; beat++)
        {
            read.Clock.Advance(TimeSpan.FromSeconds(25));
            var reads = read.Lines.Reads;
            await read.Lines.WriteAsync($$"""{"schemaVersion":2,"waiting":["{{Numbered(2)}}"]}""");
            await read.Lines.ReadingAsync(reads, ct);
        }
        read.Clock.Advance(TimeSpan.FromSeconds(25));
        Assert.False(next.IsCompleted);
        await read.Lines.WriteAsync(Line(Numbered(2)));

        Assert.True(await next);
        Assert.Equal(Numbered(2), read.Current);
    }

    [Fact]
    public async Task The_whole_read_ends_at_the_wait_plus_the_timeout()
    {
        await using var read = Reading.Of(documents: 7, waitSeconds: 10);
        for (var n = 1; n <= 6; n++)
        {
            await read.GivenAsync(n);
            if (n < 6) read.Clock.Advance(TimeSpan.FromSeconds(25));
        }

        var next = await read.WaitingAsync();
        read.Clock.Advance(TimeSpan.FromSeconds(4));
        Assert.False(next.IsCompleted);
        read.Clock.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<PlatformUnavailableException>(() => next);
    }

    [Fact]
    public async Task A_caller_that_stops_early_closes_the_answer()
    {
        var read = Reading.Of(documents: 2, waitSeconds: 0);
        await using (read) await read.GivenAsync(1);

        Assert.True(read.Lines.Disposed);
    }
}
