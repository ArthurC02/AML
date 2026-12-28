using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using Aml.Tests.Synthetic;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(DocumentCandidates))]
public class DocumentCandidateSyntheticTests
{
    private static readonly DocumentId DocumentId = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Url = "https://news.example.test/a/1";

    private static DocumentRecord Document(string text) =>
        new(DocumentId, Url, DocumentStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null, Url, "text/html", "詐欺案起訴",
            new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text, DocumentReadings.Read(new(DocumentId, text), null, []).Persons, []);

    [Theory]
    [InlineData("")]
    [InlineData("\"jobId\":null,\"batchId\":null,")]
    public void A_document_snapshot_in_the_case_files_is_read_as_the_document_with_its_hash_and_never_as_an_attachment(string earlierProperties)
    {
        var written = DocumentSnapshots.Write(Document("被告王大明涉嫌詐欺。"));
        Assert.DoesNotContain("jobId", written, StringComparison.Ordinal);
        var files = new Dictionary<string, string>(SyntheticCaseGenerator.Generate()[0].Files)
        {
            [DocumentSnapshots.FileName(DocumentId)] = "{" + earlierProperties + written[1..],
        };

        var input = TxtCaseReader.ReadFiles(files);

        Assert.Equal("被告王大明涉嫌詐欺。", Assert.Single(input.Documents!).Text);
        Assert.Matches("^[0-9A-F]{64}$", input.SourceHashes![DocumentSnapshots.FileName(DocumentId)]);
        Assert.DoesNotContain(input.Subject.Findings.Written(), f => f.StartsWith(CaseExport.UnsupportedAttachment, StringComparison.Ordinal));
        Assert.Equal(DocumentSnapshots.TextHash("被告王大明涉嫌詐欺。"),
            AnalysisLineage.Of(input, [], new DateOnly(2026, 11, 27), "test", IdentityRules.Default).Documents!.Single().TextHash);
        Assert.Throws<CaseInputException>(() => TxtCaseReader.ReadFiles(new Dictionary<string, string>(files) { [DocumentSnapshots.FileName(DocumentId)] = "{}" }));
    }
}
