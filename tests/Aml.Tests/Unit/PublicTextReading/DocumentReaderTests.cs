using Aml.Core.PublicTextReading.Documents;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(DocumentReader))]
public class DocumentReaderTests
{
    [Theory]
    [InlineData(null, 1)]
    [InlineData("TPDM,115,金訴,101,20261130,1", 0)]
    public async Task The_page_assessor_is_asked_for_a_web_page_and_never_for_a_judgment(string? judgment, int asked)
    {
        var assessor = new RecordingPageAssessor(new PageAssessorAnswer(PageCategory.Crime, false, []));
        var document = FactDocuments.Read() with { Text = "被告張文華涉嫌詐欺，遭起訴。", JudgmentId = judgment is null ? null : JudgmentId.Parse(judgment) };

        var reading = await new DocumentReader(pageAssessing: new(assessor, new ManualTimeProvider(FactDocuments.Fetched)))
            .ReadAsync(document, null, new(new("j-1"), true, null, () => Task.CompletedTask), TestContext.Current.CancellationToken);

        Assert.Equal((asked, asked == 1, "張文華"), (assessor.Sent.Count, reading!.PageAssessment is not null, Assert.Single(reading.Persons).Name));
    }
}
