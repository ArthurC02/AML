using System.Net;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.GoogleCloud;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PersonIndex), typeof(NameKeyFact), typeof(KeyedPages))]
public class PersonIndexTests
{
    private static readonly DocumentSource[] Both = [DocumentSource.Judgment, DocumentSource.WebPage];

    private static Task<KeyedPages> Read(TableStub tables) =>
        new PersonIndex(tables.Api(new ManualTimeProvider(FactPages.ReadAt)), FactStoreStub.Settings).ReadAsync(TestContext.Current.CancellationToken);

    private static PageRecord Page(string text, int n = 1) => LookupPages.Of(text, LookupPages.Day, url: $"https://news.example.test/{n}");

    private static string Row(string key, PageRecord page) => $$"""{"name_key":"{{key}}","document_key":"WEB:{{page.PageId}}"}""";

    // Two persons of one name are one row, and a masked name is none: platform-contract.md#the-fact-store-bigquery.
    [Fact]
    public void A_page_s_keys_find_the_page_and_say_nothing_of_the_persons()
    {
        var page = Page("") with { Persons = [FactPages.Person(1), FactPages.Person(2), FactPages.Person(3, "張○華"), FactPages.Person(4, "Chang Wen-hua")] };

        var rows = FactRows.Of(new FactReading(page, FactPages.ReadAt)).Where(r => r.Table == FactTables.NameKey).ToList();

        Assert.Equal([Row("張文華", page), Row("CHANGWENHUA", page), Row("WENHUACHANG", page)], rows.Select(r => r.Json));
        Assert.Equal(["張文華", "CHANGWENHUA", "WENHUACHANG"], rows.Select(r => r.Key));
    }

    [Fact]
    public async Task The_whole_table_is_read_part_by_part_and_each_page_found_once()
    {
        PageRecord[] pages = [Page("被告張文華遭起訴。", 1), Page("被告張文華遭起訴。證人林雅婷到庭。", 2), Page("證人林雅婷到庭。", 3)];
        using var tables = new TableStub(rowsPerAnswer: 2);
        tables.Hold(pages);

        var index = await Read(tables);

        Assert.Equal((4, 0), (index.Rows, index.Skipped));
        Assert.Equal([pages[0].PageId, pages[1].PageId], index.Find(["張文華"], Both));
        Assert.Equal(3, index.Find(["張文華", "林雅婷"], Both).Count);
        Assert.Empty(index.Find(["王大明"], Both));
        // Rows, never a query: no job is made and no name is in a request.
        Assert.All(tables.Requests, r => Assert.Equal((HttpMethod.Get, null), (r.Method, r.Content)));
        const string table = "GET https://bigquery.googleapis.com/bigquery/v2/projects/aml-public/datasets/aml_public/tables/";
        const string fields = "name_key%2Cdocument_key";
        Assert.Equal([$"{table}tombstone/data?selectedFields=document_key", $"{table}name_key/data?selectedFields={fields}", $"{table}name_key/data?selectedFields={fields}&pageToken=2"], tables.Urls);
    }

    // A judgment's row is its own key, JY: and the court's id, and finds the page object held under that key's hash.
    [Theory]
    [InlineData("WEB,JY", DocumentSource.WebPage, DocumentSource.Judgment)]
    [InlineData("WEB", DocumentSource.WebPage)]
    [InlineData("JY", DocumentSource.Judgment)]
    [InlineData("")]
    public async Task A_document_is_found_among_the_sources_asked_for(string expected, params DocumentSource[] sources)
    {
        PageRecord page = Page("被告張文華遭起訴。"), judgment = LookupPages.Judgment("被告張文華遭起訴。");
        using var tables = new TableStub();
        tables.Hold(page, judgment);
        Assert.Contains("\"JY:TPDM,115,金訴,1,20260615,1\"", tables.Tables["name_key"][1], StringComparison.Ordinal);

        var found = (await Read(tables)).Find(["張文華"], sources);

        Assert.Equal(expected, string.Join(',', found.Select(id => id == page.PageId ? "WEB" : id == PageId.Of("JY:TPDM,115,金訴,1,20260615,1") ? "JY" : "?")));
    }

    [Fact]
    public async Task A_removed_document_is_not_found()
    {
        PageRecord[] pages = [Page("被告張文華遭起訴。", 1), Page("被告張文華遭起訴。", 2), LookupPages.Judgment("被告張文華遭起訴。")];
        using var tables = new TableStub();
        tables.Hold(pages);
        tables.Tables["tombstone"].AddRange([$$"""{"f":[{"v":"WEB:{{pages[0].PageId}}"}]}""", """{"f":[{"v":"JY:TPDM,115,金訴,1,20260615,1"}]}"""]);

        Assert.Equal([pages[1].PageId], (await Read(tables)).Find(["張文華"], Both));
    }

    [Theory]
    [InlineData("""{"f":[{"v":"張文華"},{"v":"JY:"}]}""")]
    [InlineData("""{"f":[{"v":"張文華"},{"v":"TXT:1"}]}""")]
    [InlineData("""{"f":[{"v":"張文華"},{"v":"WEB:1"}]}""")]
    [InlineData("""{"f":[{"v":"張文華"},{"v":null}]}""")]
    [InlineData("""{"f":[{"v":null},{"v":"WEB:1"}]}""")]
    [InlineData("""{"f":[{"v":"張文華"}]}""")]
    [InlineData("""{"f":null}""")]
    [InlineData("""{"f":["張文華"]}""")]
    [InlineData("1")]
    public async Task A_row_that_cannot_be_read_is_counted_and_the_others_kept(string row)
    {
        var page = Page("被告張文華遭起訴。");
        using var tables = new TableStub();
        tables.Tables["name_key"].Add(row);
        tables.Hold(page);

        var index = await Read(tables);

        Assert.Equal((1, 1), (index.Rows, index.Skipped));
        Assert.Equal([page.PageId], index.Find(["張文華"], Both));
    }

    [Theory]
    [InlineData("張文華", "BigQuery's rows could not be read.")]
    [InlineData("{}", "BigQuery's rows could not be read.")]
    [InlineData("""{"totalRows":"2"}""", "BigQuery answered fewer rows than the table has.")]
    public async Task A_read_that_is_not_whole_is_none_and_quotes_no_row(string answer, string expected)
    {
        using var tables = new TableStub();
        tables.Instead = table => table == "name_key" ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) } : null;

        var thrown = await Assert.ThrowsAsync<GoogleApiException>(() => Read(tables));

        Assert.Equal(expected, thrown.Message);
        Assert.DoesNotContain("張文華", thrown.ToString(), StringComparison.Ordinal);
    }
}
