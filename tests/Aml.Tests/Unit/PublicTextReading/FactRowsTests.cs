using System.Text.Json;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(FactRows), typeof(FactTables), typeof(FactColumn), typeof(FactReading))]
public class FactRowsTests
{
    private static readonly string Document = $"\"WEB:{FactDocuments.Id}\"";
    private static readonly string Extraction = $"\"WEB:{FactDocuments.Id}@{FactDocuments.ReadAtText}\"";

    private static IReadOnlyList<FactRow> Rows(DocumentRecord document) => [.. FactRows.Of(new FactReading(document, FactDocuments.ReadAt)).Where(r => r.Table != FactTables.NameKey)];

    private static void Holds(FactRow row, string column, string expected) =>
        Assert.Equal(expected, JsonDocument.Parse(row.Json).RootElement.GetProperty(column).GetRawText());

    private static string Quoted(string expected) => expected.Replace('\'', '"').Replace("$document", Document, StringComparison.Ordinal)
        .Replace("$extraction", Extraction, StringComparison.Ordinal).Replace("$hash", $"\"{FactDocuments.Hash}\"", StringComparison.Ordinal);

    private const string OfTheReading = "{'extraction_id':$extraction,'document_key':$document,'read_at':'2026-12-04T01:30:05.000000Z',";

    [Theory]
    [InlineData(0, "{'document_key':$document,'url':'https://news.example.test/a','final_url':'https://news.example.test/b','title':'詐欺案',"
        + "'fetched_at':'2026-12-04T01:30:00.000000Z','content_hash':$hash,'published_on':'2026-12','published_on_precision':'MONTH',"
        + "'published_on_source':'UPDATE_DATE','status':'READ','problem':null}")]
    [InlineData(1, OfTheReading + "'person_n':1,'name':'張文華','forms':['張文華','張男'],'roles':['被告'],'party':'SUSPECT','read_by':'RULE_READ',"
        + "'stated_age':45,'stated_birth_dates':[{'value':'1981-05','precision':'MONTH'}],'stated_gender':'MALE',"
        + "'identifiers':[{'kind':'RESIDENCE','value':'臺北市'},{'kind':'ID_NUMBER','value':'A12****789'},{'kind':'OCCUPATION','value':'會計'}],"
        + "'residence':['臺北市'],'occupation':['會計'],'stage':'INDICTED','stage_basis':'STAGE_KEYWORD',"
        + "'evidence':[{'field':'name','offset':2,'length':3},{'field':'name','offset':20,'length':2},"
        + "{'field':'identifiers','offset':9,'length':3},{'field':'identifiers','offset':14,'length':2}]}")]
    [InlineData(3, OfTheReading + "'event_n':1,'person_n':1,'step':'INDICTMENT','offence_category':['FRAUD'],"
        + "'dates':[{'text':'12月3日','value':'2026-12-03','precision':'DAY'}],'certainty':'STATED','quote':'遭起訴。','offset':17}")]
    [InlineData(6, "{'extraction_id':$extraction,'document_key':$document,'content_hash':$hash,'schema_version':1,'read_at':'2026-12-04T01:30:05.000000Z'}")]
    public void A_row_holds_what_the_contract_says(int row, string expected) => Assert.Equal(Quoted(expected), Rows(FactDocuments.Full())[row].Json);

    [Theory]
    [InlineData(2, OfTheReading + "'person_n':2,'name':'林雅婷','forms':['林雅婷'],'roles':[],'party':null,'read_by':'MODEL_READ','stated_age':null,'stated_birth_dates':[],"
        + "'stated_gender':null,'identifiers':[],'residence':[],'occupation':[],'stage':'UNKNOWN','stage_basis':null,'evidence':[]}")]
    [InlineData(4, OfTheReading + "'event_n':2,'person_n':null,'step':'SEARCH','offence_category':['FRAUD'],"
        + "'dates':[{'text':'日前','value':null,'precision':null}],'certainty':'STATED','quote':'檢方搜索。','offset':null}")]
    [InlineData(5, OfTheReading + "'event_n':3,'person_n':null,'step':'APPEAL','offence_category':['FRAUD'],'dates':[],'certainty':'STATED','quote':'提起上訴。','offset':40}")]
    public void A_value_not_read_stays_missing(int row, string expected) => Assert.Equal(Quoted(expected), Rows(FactDocuments.Full())[row].Json);

    [Fact]
    public void A_document_with_no_publication_date_says_so()
    {
        var document = Rows(FactDocuments.Read())[0];

        Holds(document, "published_on", "null");
        Holds(document, "published_on_precision", "null");
        Holds(document, "published_on_source", "\"MISSING\"");
    }

    [Fact]
    public void The_document_comes_first_and_the_extraction_last() =>
        Assert.Equal(["document", "person", "person", "event", "event", "event", "extraction"], Rows(FactDocuments.Full()).Select(r => r.Table.Name));

    [Theory]
    [InlineData(DocumentStatus.Refused, "NOT_FOUND", "\"REFUSED\"")]
    [InlineData(DocumentStatus.Failed, "UNREACHABLE", "\"FAILED\"")]
    public void A_document_not_read_is_a_document_row_only(DocumentStatus status, string problem, string expected)
    {
        var row = Assert.Single(Rows(new DocumentRecord(FactDocuments.Id, FactDocuments.Url, status, FactDocuments.Fetched, problem, FetchedAt: FactDocuments.Fetched)));

        Assert.Equal("document", row.Table.Name);
        Holds(row, "status", expected);
        Holds(row, "problem", $"\"{problem}\"");
        Holds(row, "content_hash", "null");
        Holds(row, "published_on_source", "null");
    }

    [Theory]
    [InlineData("fetched_at")]
    [InlineData("content_hash")]
    public void A_required_value_the_document_lacks_is_named_and_nothing_stands_in_for_it(string column)
    {
        var document = column == "fetched_at" ? FactDocuments.Full() with { FetchedAt = null } : FactDocuments.Full() with { ContentHash = null };

        Assert.Equal($"The page has no value for {column}, which its row must have.", Assert.Throws<InvalidDataException>(() => Rows(document)).Message);
    }

    [Fact]
    public void An_instant_is_cut_to_the_microsecond_the_store_keeps() =>
        Assert.Equal("2026-12-04T01:30:05.123456Z", new FactReading(FactDocuments.Read(), FactDocuments.ReadAt.AddTicks(1234567)).ReadAt);
}
