using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests.Unit.PublicTextReading;

// The columns and what each holds: platform-contract.md#the-fact-store-bigquery.
[Unit(typeof(FactRows), typeof(FactTables), typeof(FactColumn), typeof(FactReading))]
public class FactRowsTests
{
    private static readonly string Document = $"\"WEB:{FactPages.Id}\"";
    private static readonly string Extraction = $"\"WEB:{FactPages.Id}@{FactPages.ReadAtText}\"";

    // The name keys have their own tests (NameKeyRowsTests).
    private static IReadOnlyList<FactRow> Rows(PageRecord page) => [.. FactRows.Of(new FactReading(page, FactPages.ReadAt)).Where(r => r.Table != FactTables.NameKey)];

    private static void Holds(FactRow row, string column, string expected) =>
        Assert.Equal(expected, JsonDocument.Parse(row.Json).RootElement.GetProperty(column).GetRawText());

    private static string Quoted(string expected) => expected.Replace('\'', '"').Replace("$document", Document, StringComparison.Ordinal).Replace("$extraction", Extraction, StringComparison.Ordinal);

    // Rows of the full page: 0 the document, 1 and 2 the persons, 3 to 5 the events, 6 the extraction.
    [Theory]
    [InlineData(0, "document_key", "$document")]
    [InlineData(0, "kind", "null")]
    [InlineData(0, "url", "'https://news.example.test/a'")]
    [InlineData(0, "final_url", "'https://news.example.test/b'")]
    [InlineData(0, "publisher", "null")]
    [InlineData(0, "title", "'詐欺案'")]
    [InlineData(0, "fetched_at", "'2026-12-04T01:30:00.000000Z'")]
    [InlineData(0, "content_hash", "'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'")]
    [InlineData(0, "text_uri", "null")]
    [InlineData(0, "published_on", "'2026-12'")]
    [InlineData(0, "published_on_precision", "'MONTH'")]
    [InlineData(0, "published_on_source", "'UPDATE_DATE'")]
    [InlineData(0, "status", "'READ'")]
    [InlineData(0, "problem", "null")]
    [InlineData(1, "extraction_id", "$extraction")]
    [InlineData(1, "document_key", "$document")]
    [InlineData(1, "read_at", "'2026-12-04T01:30:05.000000Z'")]
    [InlineData(1, "person_n", "1")]
    [InlineData(1, "name", "'張文華'")]
    [InlineData(1, "forms", "['張文華','張男']")]
    [InlineData(1, "masked", "null")]
    [InlineData(1, "roles", "['被告']")]
    [InlineData(1, "party", "'SUSPECT'")]
    [InlineData(1, "read_by", "'RULE_READ'")]
    [InlineData(1, "stated_age", "45")]
    [InlineData(1, "stated_birth_dates", "[{'value':'1981-05','precision':'MONTH'}]")]
    [InlineData(1, "stated_gender", "'MALE'")]
    [InlineData(1, "identifiers", "[{'kind':'RESIDENCE','value':'臺北市'},{'kind':'ID_NUMBER','value':'A12****789'},{'kind':'OCCUPATION','value':'會計'}]")]
    [InlineData(1, "residence", "['臺北市']")]
    [InlineData(1, "occupation", "['會計']")]
    [InlineData(1, "stage", "'INDICTED'")]
    [InlineData(1, "stage_basis", "'STAGE_VOTE_UNANIMOUS'")]
    [InlineData(1, "stage_reason_codes", "['STAGE_READER_NO_ANSWER']")]
    [InlineData(1, "stage_readers", "[{'reader':'rules','stage':'INDICTED','quote':null},{'reader':'llm','stage':null,'quote':null},{'reader':'classifier','stage':'UNKNOWN','quote':'遭起訴'}]")]
    [InlineData(1, "evidence", "[{'field':'name','quote':null,'offset':2,'length':3},{'field':'name','quote':null,'offset':20,'length':2},{'field':'identifiers','quote':null,'offset':9,'length':3},{'field':'identifiers','quote':null,'offset':14,'length':2}]")]
    [InlineData(3, "extraction_id", "$extraction")]
    [InlineData(3, "document_key", "$document")]
    [InlineData(3, "read_at", "'2026-12-04T01:30:05.000000Z'")]
    [InlineData(3, "event_n", "1")]
    [InlineData(3, "person_n", "1")]
    [InlineData(3, "step", "'INDICTMENT'")]
    [InlineData(3, "offence_category", "['FRAUD']")]
    [InlineData(3, "court", "null")]
    [InlineData(3, "case_number", "null")]
    [InlineData(3, "dates", "[{'text':'12月3日','value':'2026-12-03','precision':'DAY'}]")]
    [InlineData(3, "certainty", "'STATED'")]
    [InlineData(3, "quote", "'遭起訴。'")]
    [InlineData(3, "offset", "17")]
    [InlineData(3, "length", "null")]
    [InlineData(6, "extraction_id", "$extraction")]
    [InlineData(6, "document_key", "$document")]
    [InlineData(6, "content_hash", "'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'")]
    [InlineData(6, "schema_version", "1")]
    [InlineData(6, "pipeline_version", "null")]
    [InlineData(6, "rules_version", "null")]
    [InlineData(6, "models", "[]")]
    [InlineData(6, "prompt_hash", "null")]
    [InlineData(6, "read_at", "'2026-12-04T01:30:05.000000Z'")]
    [InlineData(6, "findings", "[]")]
    public void A_column_holds_what_the_contract_says(int row, string column, string expected) => Holds(Rows(FactPages.Full())[row], column, Quoted(expected));

    // Never a default: no age 0, no UNKNOWN party, no invented date.
    [Theory]
    [InlineData(2, "party", "null")]
    [InlineData(2, "stated_age", "null")]
    [InlineData(2, "stated_birth_dates", "[]")]
    [InlineData(2, "stated_gender", "null")]
    [InlineData(2, "identifiers", "[]")]
    [InlineData(2, "stage", "'UNKNOWN'")]
    [InlineData(2, "stage_basis", "null")]
    [InlineData(2, "stage_readers", "[]")]
    [InlineData(2, "evidence", "[]")]
    [InlineData(4, "person_n", "null")]
    [InlineData(4, "offset", "null")]
    [InlineData(4, "dates", "[{'text':'日前','value':null,'precision':null}]")]
    [InlineData(5, "event_n", "3")]
    [InlineData(5, "dates", "[]")]
    public void A_value_not_read_stays_missing(int row, string column, string expected) => Holds(Rows(FactPages.Full())[row], column, Quoted(expected));

    [Fact]
    public void A_page_with_no_publication_date_says_so()
    {
        var document = Rows(FactPages.Read())[0];

        Holds(document, "published_on", "null");
        Holds(document, "published_on_precision", "null");
        Holds(document, "published_on_source", "\"MISSING\"");
    }

    [Fact]
    public void The_document_comes_first_and_the_extraction_last() =>
        Assert.Equal(["document", "person", "person", "event", "event", "event", "extraction"], Rows(FactPages.Full()).Select(r => r.Table.Name));

    [Theory]
    [InlineData(PageStatus.Refused, "NOT_FOUND", "\"REFUSED\"")]
    [InlineData(PageStatus.Failed, "UNREACHABLE", "\"FAILED\"")]
    public void A_page_not_read_is_a_document_row_only(PageStatus status, string problem, string expected)
    {
        var row = Assert.Single(Rows(new PageRecord(FactPages.Id, FactPages.Url, status, FactPages.Fetched, problem, FetchedAt: FactPages.Fetched)));

        Assert.Equal("document", row.Table.Name);
        Holds(row, "status", expected);
        Holds(row, "problem", $"\"{problem}\"");
        Holds(row, "content_hash", "null");
        Holds(row, "published_on_source", "null");
    }

    [Theory]
    [InlineData("fetched_at")]
    [InlineData("content_hash")]
    public void A_required_value_the_page_lacks_is_named_and_nothing_stands_in_for_it(string column)
    {
        var page = column == "fetched_at" ? FactPages.Full() with { FetchedAt = null } : FactPages.Full() with { ContentHash = null };

        Assert.Equal($"The page has no value for {column}, which its row must have.", Assert.Throws<InvalidDataException>(() => Rows(page)).Message);
    }

    [Fact]
    public void An_instant_is_cut_to_the_microsecond_the_store_keeps() =>
        Assert.Equal("2026-12-04T01:30:05.123456Z", new FactReading(FactPages.Read(), FactPages.ReadAt.AddTicks(1234567)).ReadAt);
}
