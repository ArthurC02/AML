using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformDocuments))]
public class PlatformDocumentLinesTests
{
    private static readonly DocumentId Other = Numbered(1), Unasked = Numbered(2);

    [Theory]
    [InlineData(0, "")]
    [InlineData(30, ",\"waitSeconds\":30")]
    public async Task The_documents_of_one_request_are_one_getDocuments_request_read_a_line_at_a_time(int waitSeconds, string waitField)
    {
        var ct = TestContext.Current.CancellationToken;
        var observed = new List<(string, int?)>();
        var platform = new PlatformStub(_ => Streamed(Line(Other), Line(Id, ReadDocuments.Rich().ToJsonString()), End()));

        var documents = await Client(platform, observe: (operation, status, _) => observed.Add((operation, status)))
            .GetAllAsync([Other, Id, Id], TimeSpan.FromSeconds(waitSeconds), ct).ToListAsync(ct);

        Assert.Equal([(Other, (DocumentId?)null), (Id, Id)], documents.Select(p => (p.DocumentId, p.Record?.DocumentId)));
        var (request, body) = Assert.Single(platform.Sent);
        Assert.Equal((HttpMethod.Post, "http://platform.test/v1/documents/lookup", $$"""{"documentIds":["{{Other}}","{{Id}}"]{{waitField}},"includeText":true}"""),
            (request.Method, request.RequestUri!.AbsoluteUri, body));
        Assert.Equal(["Accept"], request.Headers.Select(h => h.Key));
        Assert.Equal([("getDocuments", (int?)200)], observed);
    }

    [Fact]
    public async Task A_field_this_client_does_not_know_is_taken_on_every_line_at_any_depth()
    {
        string[] lines = [Line(Other), $$"""{"waiting":["{{Id}}"]}""", Line(Id, ReadDocuments.Rich().ToJsonString()), End()];
        var platform = new PlatformStub(_ => Streamed([.. lines.Select(l => l.Replace("{\"", "{\"added\":{\"later\":[1]},\"", StringComparison.Ordinal))]));

        var documents = await Client(platform).GetAllAsync([Other, Id], TimeSpan.Zero, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal([Other, Id], documents.Select(d => d.DocumentId));
    }

    [Theory]
    [InlineData("cut", nameof(PlatformUnavailableException), "The platform's answer ended before its last line.")]
    [InlineData("html", nameof(PlatformUnavailableException), "Something other than the platform answered: the answer does not parse as JSON.")]
    [InlineData("another", nameof(PlatformUnavailableException), "The platform's getDocuments answered what was not asked for.")]
    [InlineData("twice", nameof(PlatformUnavailableException), "The platform's getDocuments answered the same twice.")]
    [InlineData("pending", nameof(PlatformUnavailableException), "The platform answered a document still PENDING as settled.")]
    [InlineData("unfaithful", nameof(PlatformUnavailableException), "The platform's document holds no valid value at $.document.persons[0].name.")]
    [InlineData("end", nameof(PlatformUnavailableException), "The platform's last line does not name all that was asked for and not answered.")]
    [InlineData("heartbeat", nameof(PlatformUnavailableException), "The platform's heartbeat names what was not asked for or is already answered.")]
    [InlineData("heartbeat-unasked", nameof(PlatformUnavailableException), "The platform's heartbeat names what was not asked for or is already answered.")]
    public async Task A_bad_line_after_a_valid_one_fails_the_read_and_the_valid_document_stays_yielded(string bad, string exception, string message)
    {
        var ct = TestContext.Current.CancellationToken;
        string[] lines = bad == "cut" ? [Line(Other)] : [Line(Other), BadLine(bad)];
        var yielded = new List<DocumentId>();

        var e = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var document in Client(new PlatformStub(_ => Streamed(lines))).GetAllAsync([Other, Id], TimeSpan.Zero, ct)) yielded.Add(document.DocumentId);
        });

        Assert.Equal((exception, message), (e.GetType().Name, e.Message));
        Assert.Equal([Other], yielded);
    }

    private static string BadLine(string bad) => bad switch
    {
        "html" => "<html>busy</html>",
        "another" => Line(Unasked),
        "twice" => Line(Other),
        "pending" => Line(Id, Pending),
        "unfaithful" => Line(Id, ReadDocuments.Rich().With("persons/0/name", "\"李四\"").ToJsonString()),
        "end" => End(),
        "heartbeat" => $$"""{"waiting":["{{Other}}"]}""",
        _ => $$"""{"waiting":["{{Unasked}}"]}""",
    };

    private const string Contradicts = "The platform's last line contradicts itself: its end or its complete is not what its pending says.";

    [Theory]
    [InlineData("\"end\":true,\"complete\":true,", false, null)]
    [InlineData("\"end\":true,\"complete\":false,", true, null)]
    [InlineData("\"end\":true,\"complete\":true,", true, Contradicts)]
    [InlineData("\"end\":true,\"complete\":false,", false, Contradicts)]
    [InlineData("\"end\":false,\"complete\":true,", false, Contradicts)]
    [InlineData("\"end\":false,\"complete\":false,", true, Contradicts)]
    [InlineData("\"end\":true,", true, "The platform's getDocuments answer holds no valid value at $.")]
    [InlineData("\"complete\":true,", false, "The platform's getDocuments answer holds no valid value at $.")]
    public async Task The_last_line_s_end_and_complete_agree_with_its_pending(string ends, bool pending, string? message)
    {
        var ct = TestContext.Current.CancellationToken;
        var last = $$"""{{{ends}}"pending":[{{(pending ? $"\"{Id}\"" : "")}}]}""";
        string[] lines = pending ? [last] : [Line(Id), last];
        var reading = Client(new PlatformStub(_ => Streamed(lines))).GetAllAsync([Id], TimeSpan.Zero, ct).ToListAsync(ct).AsTask();

        if (message is null) Assert.Equal(pending ? 0 : 1, (await reading).Count);
        else Assert.Equal(message, (await Assert.ThrowsAsync<PlatformUnavailableException>(() => reading)).Message);
    }
}
