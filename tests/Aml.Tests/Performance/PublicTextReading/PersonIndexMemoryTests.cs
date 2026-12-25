using System.Globalization;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests.Performance.PublicTextReading;

[Performance(typeof(KeyedPages))]
public class PersonIndexMemoryTests
{
    // 12 bytes a row, 32 and a bit a page: with three rows a page, 22.71 bytes a row. Building allocates what is then held and nothing
    // else, and is counted on this thread alone, whatever other tests allocate.
    [Fact]
    public void A_million_rows_are_held_in_under_23_bytes_each()
    {
        const int rows = 1_000_000, rowsPerPage = 3;
        var read = Read(rows, rowsPerPage);
        var before = GC.GetAllocatedBytesForCurrentThread();

        var pages = read.Build();

        var held = (double)(GC.GetAllocatedBytesForCurrentThread() - before) / rows;
        TestContext.Current.SendDiagnosticMessage($"{held.ToString("0.00", CultureInfo.InvariantCulture)} bytes a row held");
        Assert.InRange(held, 22, 23);
        Assert.Equal([PageId.Of($"https://news.example.test/{(rows - 1) / rowsPerPage}")], pages.Find([$"KEY{rows - 1}"], [DocumentSource.WebPage]));
        Assert.Equal(rows, pages.Rows);
    }

    private static KeyedPages.Builder Read(int rows, int rowsPerPage)
    {
        var read = new KeyedPages.Builder();
        var page = default(PageId);
        for (var i = 0; i < rows; i++)
        {
            page = i % rowsPerPage == 0 ? PageId.Of($"https://news.example.test/{i / rowsPerPage}") : page;
            read.Add($"KEY{i}", page, DocumentSource.WebPage);
        }
        return read;
    }
}
