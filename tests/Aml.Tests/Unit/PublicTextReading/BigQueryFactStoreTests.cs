using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Hosting.PublicTextReading;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;
using Aml.Services.Ports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(BigQueryFactStore), typeof(FactStatements), typeof(FactStoreSettings), typeof(FactStoreConfiguration))]
public class BigQueryFactStoreTests
{
    [Fact]
    public async Task A_reading_is_one_transaction_with_its_rows_as_parameters()
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        await server.AppendAsync(FactPages.Full());

        var id = Assert.Single(server.Made);
        Assert.Matches("^facts-[0-9a-f]{64}-1$", id);
        var asked = $"GET https://bigquery.googleapis.com/bigquery/v2/projects/aml-public/jobs/{id}?location=asia-east1";
        Assert.Equal([asked, "POST https://bigquery.googleapis.com/bigquery/v2/projects/aml-public/jobs", asked], server.Requests);
        var body = Assert.Single(server.Bodies);
        var (job, query) = (JsonDocument.Parse(body).RootElement, FactStoreStub.Query(body));
        Assert.Equal($$"""{"projectId":"aml-public","jobId":"{{id}}","location":"asia-east1"}""", job.GetProperty("jobReference").GetRawText());
        Assert.Equal(("600000", false, "NAMED"), (job.GetProperty("configuration").GetProperty("jobTimeoutMs").GetString(),
            query.GetProperty("useLegacySql").GetBoolean(), query.GetProperty("parameterMode").GetString()));
        var sql = query.GetProperty("query").GetString()!;
        Assert.StartsWith("BEGIN TRANSACTION;\nINSERT INTO `aml-public.aml_public.document` (", sql, StringComparison.Ordinal);
        Assert.EndsWith(");\nCOMMIT TRANSACTION;", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("張文華", sql, StringComparison.Ordinal);

        var rows = FactRows.Of(new FactReading(FactPages.Full(), FactPages.ReadAt)).Select(r => r.Json).ToList();
        Assert.Equal(new Dictionary<string, string>
        {
            ["document_key"] = $"WEB:{FactPages.Id}",
            ["document"] = $"[{rows[0]}]",
            ["person"] = $"[{rows[1]},{rows[2]}]",
            ["event"] = $"[{rows[3]},{rows[4]},{rows[5]}]",
            ["name_key"] = $"[{string.Join(',', rows.Skip(6).SkipLast(1))}]",
            ["extraction"] = $"[{rows[^1]}]",
        }, FactStoreStub.Parameters(body));
    }

    // Whichever reading wrote it: a page read again adds only the names it did not have.
    [Fact]
    public void A_name_key_is_added_unless_the_document_has_it() => Assert.Equal(
        """
        INSERT INTO `aml-public.aml_public.name_key` (`name_key`, `document_key`)
        SELECT JSON_VALUE(r, '$.name_key'), JSON_VALUE(r, '$.document_key')
        FROM UNNEST(JSON_QUERY_ARRAY(@name_key)) AS r
        WHERE JSON_VALUE(r, '$.name_key') NOT IN (
          SELECT `name_key` FROM `aml-public.aml_public.name_key` WHERE `document_key` = @document_key);

        """.ReplaceLineEndings("\n"), FactStatements.Insert(FactStoreStub.Settings, FactTables.NameKey, FactPages.ReadAtText));

    // Each row is added only where the partition does not hold its key for this document: a repeat adds none, however late.
    [Fact]
    public void The_insert_reads_each_column_by_its_type_and_skips_a_row_already_there() => Assert.Equal(
        """
        INSERT INTO `aml-public.aml_public.extraction` (`extraction_id`, `document_key`, `content_hash`, `schema_version`, `pipeline_version`, `rules_version`, `models`, `prompt_hash`, `read_at`, `findings`)
        SELECT JSON_VALUE(r, '$.extraction_id'), JSON_VALUE(r, '$.document_key'), JSON_VALUE(r, '$.content_hash'), CAST(JSON_VALUE(r, '$.schema_version') AS INT64), JSON_VALUE(r, '$.pipeline_version'), JSON_VALUE(r, '$.rules_version'), ARRAY(SELECT AS STRUCT JSON_VALUE(f, '$.name') AS `name`, JSON_VALUE(f, '$.version') AS `version` FROM UNNEST(JSON_QUERY_ARRAY(r, '$.models')) AS f WITH OFFSET AS i ORDER BY i), JSON_VALUE(r, '$.prompt_hash'), CAST(JSON_VALUE(r, '$.read_at') AS TIMESTAMP), JSON_VALUE_ARRAY(r, '$.findings')
        FROM UNNEST(JSON_QUERY_ARRAY(@extraction)) AS r
        WHERE JSON_VALUE(r, '$.extraction_id') NOT IN (
          SELECT `extraction_id` FROM `aml-public.aml_public.extraction` WHERE `read_at` = TIMESTAMP '2026-12-04T01:30:05.000000Z' AND `document_key` = @document_key);

        """.ReplaceLineEndings("\n"), FactStatements.Insert(FactStoreStub.Settings, FactTables.Extraction, FactPages.ReadAtText));

    [Fact]
    public async Task A_document_version_is_looked_for_by_its_fetch_time_and_a_person_by_number()
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        await server.AppendAsync(FactPages.Full());

        var sql = FactStoreStub.Query(server.Bodies[0]).GetProperty("query").GetString()!;
        Assert.Contains("SELECT `document_key` FROM `aml-public.aml_public.document` WHERE `fetched_at` = TIMESTAMP '2026-12-04T01:30:00.000000Z' AND", sql, StringComparison.Ordinal);
        Assert.Contains("WHERE CAST(JSON_VALUE(r, '$.person_n') AS INT64) NOT IN (", sql, StringComparison.Ordinal);
        Assert.Contains("SELECT `event_n` FROM `aml-public.aml_public.event` WHERE `read_at` = TIMESTAMP '2026-12-04T01:30:05.000000Z' AND", sql, StringComparison.Ordinal);
        Assert.Contains("CAST(JSON_VALUE(r, '$.masked') AS BOOL)", sql, StringComparison.Ordinal);
    }

    // Every table's rows of the document and its tombstone, or nothing; asked again, nothing more is sent.
    [Fact]
    public async Task A_removal_is_one_transaction_and_its_repeat_none()
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        var clock = new ManualTimeProvider(FactPages.ReadAt);
        using var http = new HttpClient(server, disposeHandler: false);
        var store = new BigQueryFactStore(new GoogleApi(http, server, clock), FactStoreStub.Settings, clock);
        var judgment = LookupPages.Judgment("被告張文華遭起訴。") with { Problem = "JUDGMENT_WITHDRAWN" };

        await store.RemoveAsync(judgment, FactPages.ReadAt, TestContext.Current.CancellationToken);
        await store.RemoveAsync(judgment, FactPages.ReadAt, TestContext.Current.CancellationToken);

        Assert.Matches("^removal-[0-9a-f]{64}-1$", Assert.Single(server.Made));
        var body = Assert.Single(server.Bodies);
        Assert.Equal(new Dictionary<string, string> { ["document_key"] = $"JY:{judgment.JudgmentId}", ["reason"] = "JUDGMENT_WITHDRAWN" }, FactStoreStub.Parameters(body));
        Assert.Equal("""
            BEGIN TRANSACTION;
            IF NOT EXISTS (SELECT 1 FROM `aml-public.aml_public.document` WHERE `fetched_at` > TIMESTAMP '2026-12-04T01:30:05.000000Z' AND `document_key` = @document_key) THEN
            DELETE FROM `aml-public.aml_public.document` WHERE `fetched_at` >= TIMESTAMP '1970-01-01' AND `document_key` = @document_key;
            DELETE FROM `aml-public.aml_public.extraction` WHERE `read_at` >= TIMESTAMP '1970-01-01' AND `document_key` = @document_key;
            DELETE FROM `aml-public.aml_public.person` WHERE `read_at` >= TIMESTAMP '1970-01-01' AND `document_key` = @document_key;
            DELETE FROM `aml-public.aml_public.event` WHERE `read_at` >= TIMESTAMP '1970-01-01' AND `document_key` = @document_key;
            DELETE FROM `aml-public.aml_public.name_key` WHERE `document_key` = @document_key;
            IF EXISTS (SELECT 1 FROM `aml-public.aml_public.tombstone` WHERE `document_key` = @document_key AND `removed_at` < TIMESTAMP '2026-12-04T01:30:05.000000Z') THEN
            DELETE FROM `aml-public.aml_public.tombstone` WHERE `document_key` = @document_key;
            END IF;
            INSERT INTO `aml-public.aml_public.tombstone` (`document_key`, `removed_at`, `reason`)
            SELECT @document_key, TIMESTAMP '2026-12-04T01:30:05.000000Z', @reason FROM UNNEST([1])
            WHERE NOT EXISTS (SELECT 1 FROM `aml-public.aml_public.tombstone` WHERE `document_key` = @document_key);
            END IF;
            COMMIT TRANSACTION;
            """.ReplaceLineEndings("\n"), FactStoreStub.Query(body).GetProperty("query").GetString());
    }

    // Published again, a judgment is found again by a reading made since; a web page has no tombstone to look for.
    [Fact]
    public async Task A_judgment_s_reading_takes_an_earlier_tombstone_away_and_adds_nothing_over_a_later_one()
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        await server.AppendAsync(LookupPages.Judgment("被告張文華遭起訴。"));

        var sql = FactStoreStub.Query(Assert.Single(server.Bodies)).GetProperty("query").GetString()!;
        Assert.StartsWith("BEGIN TRANSACTION;\nIF NOT EXISTS (SELECT 1 FROM `aml-public.aml_public.tombstone` WHERE `removed_at` >= TIMESTAMP '2026-12-04T01:30:05.000000Z' AND `document_key` = @document_key) THEN\n"
            + "IF EXISTS (SELECT 1 FROM `aml-public.aml_public.tombstone` WHERE `document_key` = @document_key) THEN\n"
            + "DELETE FROM `aml-public.aml_public.tombstone` WHERE `document_key` = @document_key;\nEND IF;\nINSERT INTO `aml-public.aml_public.document` (", sql, StringComparison.Ordinal);
        Assert.EndsWith(");\nEND IF;\nCOMMIT TRANSACTION;", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reading_written_is_not_sent_again_and_another_reading_is_another_job()
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        await server.AppendAsync(FactPages.Full());
        await server.AppendAsync(FactPages.Full());
        Assert.Single(server.Bodies);

        await server.AppendAsync(FactPages.Full(), FactPages.ReadAt.AddSeconds(1));
        Assert.Equal((2, 2), (server.Bodies.Count, server.Made.Distinct().Count()));
    }

    // Two versions of the code side by side: other values or another SQL for the same rows is the same job, more rows are not.
    [Fact]
    public async Task A_job_is_named_by_the_reading_and_its_rows_keys_alone()
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        var page = FactPages.Read(FactPages.Person(1));
        await server.AppendAsync(page);
        await server.AppendAsync(page with { Title = "詐欺案" });

        var key = $"WEB:{FactPages.Id}";
        var written = $"{key}@{FactPages.ReadAtText}\ndocument {key}\nperson 1\nname_key 張文華\nextraction {key}@{FactPages.ReadAtText}";
        Assert.Equal([$"facts-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(written)))}-1"], server.Made);

        await server.AppendAsync(FactPages.Read(FactPages.Person(1), FactPages.Person(2)));
        Assert.Equal(2, server.Made.Count);
    }

    // A row's value as the parameter holds it; the request escapes its quotes and backslashes once more. A lone surrogate is
    // no character, so U+FFFD stands for it.
    [Theory]
    [InlineData("張<lone>華", "\"張\\" + "uFFFD華\"")]
    [InlineData("𠮷", "\"\\" + "uD842\\" + "uDFB7\"")]
    [InlineData(@"a\b", @"""a\\b""")]
    [InlineData("a\0b", @"""a\u0000b""")]
    [InlineData("a\u001fb", @"""a\u001Fb""")]
    [InlineData("a\nb", @"""a\nb""")]
    public async Task An_unusual_character_is_sent_as_json_writes_it(string name, string expected)
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        // An attribute cannot hold a lone surrogate: it is stored as UTF-8.
        await server.AppendAsync(FactPages.Read(FactPages.Person(1, name.Replace("<lone>", ((char)0xD800).ToString(), StringComparison.Ordinal))));

        var body = Assert.Single(server.Bodies);
        Assert.Contains($@"""name"":{expected},""forms"":[{expected}],", FactStoreStub.Parameters(body)["person"], StringComparison.Ordinal);
        var sent = $@"""name"":{expected},".Replace(@"\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        Assert.Contains(sent, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_still_pending_is_refused_and_a_page_not_read_writes_its_document_alone()
    {
        using var server = new FactStoreStub(FactStoreStub.Done);
        var pending = new PageRecord(FactPages.Id, FactPages.Url, PageStatus.Pending, FactPages.Fetched);
        await Assert.ThrowsAsync<ArgumentException>(() => server.AppendAsync(pending));
        Assert.Empty(server.Requests);

        await server.AppendAsync(pending with { Status = PageStatus.Failed, Problem = "UNREACHABLE", FetchedAt = FactPages.Fetched });

        Assert.Equal(["document", "document_key"], FactStoreStub.Parameters(Assert.Single(server.Bodies)).Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(null, "aml_public", "asia-east1", "GoogleCloud:Project is not set.")]
    [InlineData("aml-public", " ", "asia-east1", "GoogleCloud:Dataset is not set.")]
    [InlineData("aml-public", "aml_public", "", "GoogleCloud:Location is not set.")]
    [InlineData("Bad`x", "aml_public", "asia-east1", "GoogleCloud:Project must be a project id: 6 to 30 lower-case letters, digits and hyphens, a letter first and no hyphen last.")]
    [InlineData("aml-public", "bad-x", "asia-east1", "GoogleCloud:Dataset must be a dataset name: at most 1024 letters, digits and underscores.")]
    [InlineData("aml-public", "aml_public", "asia-east1\n", "GoogleCloud:Location must be a region such as asia-east1.")]
    public void A_bad_setting_stops_the_start_by_name(string? project, string? dataset, string? location, string expected) =>
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() => FactStoreSettings.Read(project, dataset, location)).Message);

    [Fact]
    public void A_host_composes_the_store_from_its_settings()
    {
        using var server = new FactStoreStub();
        using var http = new HttpClient(server, disposeHandler: false);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GoogleCloud:Project"] = "aml-public",
            ["GoogleCloud:Dataset"] = "aml_public",
            ["GoogleCloud:Location"] = "asia-east1",
        }).Build();
        var services = new ServiceCollection().AddSingleton(new GoogleApi(http, server, TimeProvider.System));
        services.AddFactStore(configuration);
        using var host = services.BuildServiceProvider();

        Assert.IsType<BigQueryFactStore>(host.GetRequiredService<IFactStore>());
        Assert.Equal(FactStoreStub.Settings, host.GetRequiredService<FactStoreSettings>());
    }
}
