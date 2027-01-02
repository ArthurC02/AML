using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.PublicTextReading;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(StageModelsConfiguration))]
public class PageAssessmentHostingTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData("false", false)]
    public async Task The_reader_assesses_pages_with_the_language_model_unless_page_assessment_is_false(string? setting, bool assesses)
    {
        var settings = new Dictionary<string, string?> { ["StageModels:LlmUrl"] = "http://ollama.test:11434", ["StageModels:LlmModel"] = "gemma4" };
        if (setting is not null) settings["StageModels:PageAssessment"] = setting;
        var services = new ServiceCollection().AddLogging().AddSingleton(TimeProvider.System);
        services.AddStageModels(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new BatchOptions());
        services.AddPageFetching();
        await using var host = services.BuildServiceProvider();
        var id = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
        var page = new DocumentRecord(id, "https://news.example.test/1", DocumentStatus.Pending, DateTimeOffset.UnixEpoch) { Text = "今天天氣晴朗。", FetchedAt = DateTimeOffset.UnixEpoch };
        var dueAlready = new ReadingAttempt(new JobId("job-1"), Last: true, DateTimeOffset.UnixEpoch, () => Task.CompletedTask);

        var reading = await host.GetRequiredService<DocumentReader>().ReadAsync(page, null, dueAlready, TestContext.Current.CancellationToken);

        Assert.Equal(assesses ? PageAssessmentStatus.Unanswered : null, reading!.PageAssessment?.Status);
        Assert.Equal(assesses, services.Any(d => d.ServiceType == typeof(IPageAssessor)));
    }

    [Fact]
    public void Without_the_language_model_no_assessor_is_registered()
    {
        var services = new ServiceCollection();

        services.AddStageModels(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["StageModels:PageAssessment"] = "true" }).Build(),
            new BatchOptions());

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IPageAssessor));
    }
}
