using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(TxtCaseReader), typeof(CaseAnalyzer))]
public class FoundPageCaseTests
{
    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "")]
    [InlineData(true, @"in\")]
    [InlineData(false, @"in\")]
    [InlineData(true, "in/")]
    public void A_document_both_received_and_found_is_one_received_document(bool foundFirst, string folder)
    {
        const string name = "司徒明德";
        var document = Document($"被告{name}涉嫌詐欺，遭臺北地檢署提起公訴。");
        var snapshot = DocumentSnapshots.Write(document);
        var input = ListSearchFiles.Case(name).ToDictionary(f => folder + f.Key, f => f.Value);
        if (foundFirst) input[folder + DocumentSnapshots.FoundFileName(document.DocumentId)] = snapshot;
        input[folder + DocumentSnapshots.FileName(document.DocumentId)] = snapshot;
        if (!foundFirst) input[folder + DocumentSnapshots.FoundFileName(document.DocumentId)] = snapshot;

        var read = TxtCaseReader.ReadFiles(input);
        var screened = Assert.Single(CaseAnalyzer.Analyze(read, TestDates.AsOf).Documents!);

        Assert.Equal((1, (IReadOnlyList<DocumentId>?)null), (read.Documents!.Count, read.FoundPageIds));
        Assert.Equal([(name, RetrievalMode.SourcePage)], screened.Persons.Select(p => (p.Name, p.Mode)));
        Assert.DoesNotContain(DocumentSnapshots.FoundFileName(document.DocumentId), read.SourceHashes!.Keys);
        Assert.Contains(DocumentSnapshots.FileName(document.DocumentId), read.SourceHashes.Keys);
        Assert.DoesNotContain(read.SourceHashes.Keys, k => k.Contains('/', StringComparison.Ordinal) || k.Contains('\\', StringComparison.Ordinal));
    }

    [Fact]
    public void A_firm_named_on_a_found_page_is_a_candidate_of_a_legal_person()
    {
        const string firm = "大明實業股份有限公司";
        var document = Document($"金管會今日裁罰{firm}新臺幣三百萬元。") with
        {
            Persons = [],
            PageAssessment = new PageAssessment(PageAssessmentStatus.Assessed, PageCategory.Regulatory, false, PageTier.Key, [new PageParty(firm, PagePartyKind.Firm)], "v"),
        };
        var input = new Dictionary<string, string>(ListSearchFiles.Case(firm, taxId: "12345675")) { [DocumentSnapshots.FoundFileName(document.DocumentId)] = DocumentSnapshots.Write(document) };

        var read = TxtCaseReader.ReadFiles(input);
        var analysis = CaseAnalyzer.Analyze(read, TestDates.AsOf);

        Assert.Equal([document.DocumentId], read.FoundPageIds);
        Assert.True(Assert.Single(Assert.Single(analysis.Documents!).Firms!).Candidate);
        Assert.Contains(analysis.Alerts, h => h.Profile.ProfileKey.ToString() == $"WEB:{document.DocumentId}-F1");
    }

    private static DocumentRecord Document(string text)
    {
        const string url = "https://news.example.com/a";
        var id = DocumentId.Of(url);
        var reading = DocumentReadings.Read(new(id, text), null);
        return new DocumentRecord(id, url, DocumentStatus.Read, DateTimeOffset.UnixEpoch, FinalUrl: url, MediaType: "text/html",
            FetchedAt: DateTimeOffset.UnixEpoch, ContentHash: DocumentSnapshots.TextHash(text), Text: text, Persons: reading.Persons, OtherEvents: reading.OtherEvents);
    }
}
