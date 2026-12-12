using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Pages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using Aml.Tests.Synthetic;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// A page snapshot pinned in a synthetic Case's files is read as the page with its hash, never as an attachment
/// (external-sources.md#common-path).
/// </summary>
[Integration(typeof(PageCandidates))]
public class PageCandidateSyntheticTests
{
    private static readonly PageId PageId = PageId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Url = "https://news.example.test/a/1";

    private static PageRecord Page(string text) =>
        new(PageId, Url, PageStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text, PageReadings.Read(PageId, text, null, []).Persons, []);

    // A file pinned before the page lost its job ids may still name them, null: it reads as the same page.
    [Theory]
    [InlineData("")]
    [InlineData("\"jobId\":null,\"batchId\":null,")]
    public void A_page_snapshot_in_the_case_files_is_read_as_the_page_with_its_hash_and_never_as_an_attachment(string earlierProperties)
    {
        var written = PageSnapshots.Write(Page("被告王大明涉嫌詐欺。"));
        Assert.DoesNotContain("jobId", written, StringComparison.Ordinal);
        var files = new Dictionary<string, string>(SyntheticCaseGenerator.Generate()[0].Files)
        {
            [PageSnapshots.FileName(PageId)] = "{" + earlierProperties + written[1..],
        };

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Equal("被告王大明涉嫌詐欺。", Assert.Single(input.Pages!).Text);
        Assert.Matches("^[0-9A-F]{64}$", input.SourceHashes![PageSnapshots.FileName(PageId)]);
        Assert.DoesNotContain(input.Subject.Findings, f => f.StartsWith(CaseExport.UnsupportedAttachment, StringComparison.Ordinal));
        Assert.Equal(PageSnapshots.TextHash("被告王大明涉嫌詐欺。"), AnalysisLineage.Of(input, [], new DateOnly(2026, 11, 27), "test").Pages!.Single().TextHash);
        Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(new Dictionary<string, string>(files) { [PageSnapshots.FileName(PageId)] = "{}" }));
    }
}
