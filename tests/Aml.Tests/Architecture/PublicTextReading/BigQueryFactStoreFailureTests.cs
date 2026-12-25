using System.Text;
using System.Text.Json;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(BigQueryFactStore), typeof(FactRows))]
public class BigQueryFactStoreFailureTests
{
    private const string Running = FactStoreStub.Running;
    private const string Done = FactStoreStub.Done;
    private const string Failed = FactStoreStub.Failed;
    private const string Warned = """{"status":{"state":"DONE","errors":[{"message":"張文華"}]}}""";
    private const string Ended = "BigQuery ended the write in an error; none of its rows were kept.";
    private const string Unreadable = "BigQuery's answer could not be read.";

    private static string Number(string job) => job.Split('-')[^1];

    [Theory]
    [InlineData(Running + "|" + Running + "|" + Done)]
    [InlineData(Warned)]
    public async Task A_job_is_followed_to_its_end_and_a_warning_is_no_failure(string course)
    {
        using var server = new FactStoreStub(course);
        await server.AppendAsync(FactPages.Full());

        // One ask finds no job yet; after the insert, one a state.
        Assert.Equal((1, 1 + course.Split('|').Length), (server.Bodies.Count, server.Requests.Count(r => r.StartsWith("GET", StringComparison.Ordinal))));
    }

    [Theory]
    [InlineData(Failed, Ended)]
    [InlineData(Running + "|" + Failed, Ended)]
    [InlineData("""{"status":{}}""", Unreadable)]
    [InlineData("張文華", Unreadable)]
    [InlineData("[]", Unreadable)]
    [InlineData("{}", Unreadable)]
    public async Task A_failure_carries_no_success_status_and_quotes_no_row(string course, string expected)
    {
        using var server = new FactStoreStub(course);
        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => server.AppendAsync(FactPages.Full()));

        Assert.Equal((expected, null), (thrown.Message, thrown.Status));
        Assert.DoesNotContain("張文華", thrown.ToString(), StringComparison.Ordinal);
    }

    // The queue's five attempts: a failed job stays failed for whoever asks again, so each delivery runs the next one.
    [Fact]
    public async Task Each_delivery_after_a_failed_job_really_tries_once_more()
    {
        using var server = new FactStoreStub(Failed, Failed, Failed, Failed, Done);
        for (var delivery = 1; delivery <= 4; delivery++)
        {
            await Assert.ThrowsAsync<GoogleApiException>(() => server.AppendAsync(FactPages.Full()));
            Assert.Equal(delivery, server.Made.Count);
        }
        await server.AppendAsync(FactPages.Full());

        Assert.Equal(["1", "2", "3", "4", "5"], server.Made.Select(Number));
        Assert.Single(server.Made.Select(id => id[..id.LastIndexOf('-')]).Distinct());
    }

    // The first ask finds no job; then the insert (twice when its answer was lost, the second a 409) and the asks for the job.
    [Theory]
    [InlineData(FactStoreStub.Unknown, false, 3)]
    [InlineData(FactStoreStub.Unknown, true, 4)]
    [InlineData(Running + "|" + FactStoreStub.Unknown, false, 4)]
    public async Task A_job_taken_and_then_unknown_is_an_error_at_once(string course, bool lost, int requests)
    {
        using var server = new FactStoreStub(course) { LosesFirstAnswer = lost };
        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => server.AppendAsync(FactPages.Full()));

        Assert.Equal(("BigQuery does not know the job of a write it took.", requests), (thrown.Message, server.Requests.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deliveries_at_once_and_an_insert_sent_twice_share_one_job(bool lost)
    {
        using var server = new FactStoreStub($"{Running}|{Running}|{Running}|{Running}|{Done}") { LosesFirstAnswer = lost };
        await server.AtOnceAsync(lost ? 1 : 2, FactPages.Full(), FactPages.ReadAt);

        Assert.Equal((1, lost ? 2 : 1), (server.Made.Count, server.Bodies.Count));
    }

    // 10 minutes at 2 s: no job yet, the new job, then one ask after each of 300 waits. The next delivery follows the same job.
    [Fact]
    public async Task A_job_that_does_not_end_is_given_up_and_no_second_one_is_started_beside_it()
    {
        using var server = new FactStoreStub(Running);
        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => server.AppendAsync(FactPages.Full()));
        Assert.Equal(("BigQuery did not end the write in time.", null, 303), (thrown.Message, thrown.Status, server.Requests.Count));

        await Assert.ThrowsAsync<GoogleApiException>(() => server.AppendAsync(FactPages.Full()));
        Assert.Single(server.Bodies);
    }

    [Fact]
    public async Task A_reading_over_one_request_is_sent_in_parts_the_extraction_in_the_last()
    {
        // Quotes and backslashes double when the row is written inside the request: the worst case for its size.
        var page = FactPages.Read([.. Enumerable.Range(1, 3).Select(n => FactPages.Person(n, new string('"', 1_000_000)))]);
        using var server = new FactStoreStub(Done);
        await server.AppendAsync(page);

        Assert.Equal(["document,document_key,person", "document_key,person", "document_key,extraction,person"],
            server.Bodies.Select(b => string.Join(',', FactStoreStub.Parameters(b).Keys.Order(StringComparer.Ordinal))));
        Assert.Equal([1, 2, 3], server.Bodies.Select(b => JsonDocument.Parse(FactStoreStub.Parameters(b)["person"]).RootElement)
            .SelectMany(rows => rows.EnumerateArray()).Select(p => p.GetProperty("person_n").GetInt32()));
        Assert.Equal(3, server.Made.Count);
        Assert.All(server.Bodies, b => Assert.InRange(Encoding.UTF8.GetByteCount(b), 1, 10_000_000));
    }

    [Fact]
    public async Task A_part_that_fails_stops_the_reading_before_its_extraction()
    {
        var page = FactPages.Read([.. Enumerable.Range(1, 3).Select(n => FactPages.Person(n, new string('"', 1_000_000)))]);
        using var server = new FactStoreStub(Done, Failed, Done);
        await Assert.ThrowsAsync<GoogleApiException>(() => server.AppendAsync(page));

        Assert.Equal(2, server.Bodies.Count);
        Assert.All(server.Bodies, b => Assert.DoesNotContain("extraction", FactStoreStub.Parameters(b).Keys));

        // The next delivery sends the failed part again and goes on; the part written stands.
        await server.AppendAsync(page);
        Assert.Equal(["1", "1", "2", "1"], server.Made.Select(Number));
    }
}
