using System.Globalization;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests.Performance.PublicTextReading;

[Performance(typeof(KeyedDocuments))]
public class PersonIndexMemoryTests
{
    [Fact]
    public void A_million_rows_are_held_in_under_23_bytes_each()
    {
        const int rows = 1_000_000, rowsPerPage = 3;
        var read = Read(rows, rowsPerPage);
        var before = GC.GetAllocatedBytesForCurrentThread();

        var documents = read.Build();

        var held = (double)(GC.GetAllocatedBytesForCurrentThread() - before) / rows;
        TestContext.Current.SendDiagnosticMessage($"{held.ToString("0.00", CultureInfo.InvariantCulture)} bytes a row held");
        Assert.True(held < 23, $"{held} bytes a row held");
        Assert.Equal([DocumentId.Of($"https://news.example.test/{(rows - 1) / rowsPerPage}")], documents.Find([$"KEY{rows - 1}"], [DocumentSource.WebPage]));
        Assert.Equal(rows, documents.Rows);
    }

    private static KeyedDocuments.Builder Read(int rows, int rowsPerPage)
    {
        var read = new KeyedDocuments.Builder();
        var document = default(DocumentId);
        for (var i = 0; i < rows; i++)
        {
            document = i % rowsPerPage == 0 ? DocumentId.Of($"https://news.example.test/{i / rowsPerPage}") : document;
            read.Add($"KEY{i}", document, DocumentSource.WebPage);
        }
        return read;
    }
}
