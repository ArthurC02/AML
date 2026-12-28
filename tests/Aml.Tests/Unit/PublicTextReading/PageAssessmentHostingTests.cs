using Aml.Core.PublicTextReading.Documents;
using Aml.Hosting.PublicTextReading;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Documents;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(StageModelsConfiguration))]
public class PageAssessmentHostingTests
{
    private sealed class Capturing : ILogger
    {
        public List<(LogLevel Level, string Message, IReadOnlyList<KeyValuePair<string, object?>> State)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), state as IReadOnlyList<KeyValuePair<string, object?>> ?? []));
    }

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
        var page = new DocumentRecord(DocumentId, "https://news.example.test/1", DocumentStatus.Pending, DateTimeOffset.UnixEpoch) { Text = "今天天氣晴朗。", FetchedAt = DateTimeOffset.UnixEpoch };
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

    private static readonly DocumentId DocumentId = DocumentId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Party = "獨特當事人名稱甲乙丙";

    [Theory]
    [InlineData(true, "ASSESSED", "CRIME", "KEY", 1)]
    [InlineData(false, "UNANSWERED", "-", "-", 0)]
    public void An_assessment_is_logged_with_the_document_the_counts_the_codes_and_the_time_and_nothing_else(bool assessed, string outcome, string category, string tier, int parties)
    {
        var log = new Capturing();
        var assessment = assessed
            ? new PageAssessment(PageAssessmentStatus.Assessed, PageCategory.Crime, false, PageTier.Key, [new PageParty(Party, PagePartyKind.Person)], "gemma4:b64492afbfab")
            : new PageAssessment(PageAssessmentStatus.Unanswered, null, false, null, [], "gemma4:b64492afbfab");

        ReadingLog.ObservePageAssessments(log)(new(DocumentId, 2, assessment, TimeSpan.FromMilliseconds(1234)));

        var (level, message, state) = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Information, level);
        Assert.Equal($"Page {DocumentId} assessed: 2 pieces asked, {outcome}, category {category}, tier {tier}, {parties} parties, 1234 ms", message);
        Assert.Equal(
            [("DocumentId", (object?)DocumentId.ToString()), ("Pieces", 2), ("Outcome", outcome), ("Category", category), ("Tier", tier), ("Parties", parties), ("ElapsedMs", 1234d),
                ("{OriginalFormat}", "Page {DocumentId} assessed: {Pieces} pieces asked, {Outcome}, category {Category}, tier {Tier}, {Parties} parties, {ElapsedMs:0} ms")],
            state.Select(kv => (kv.Key, kv.Value)));
        Assert.DoesNotContain(Party, message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_assessor_failure_is_logged_with_its_kind_only()
    {
        var log = new Capturing();

        ReadingLog.ObservePageAssessorFailures(log)("TimeoutException");

        var (level, message, state) = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Warning, "Page assessor gave no answer (TimeoutException)"), (level, message));
        Assert.Equal([("Failure", (object?)"TimeoutException"), ("{OriginalFormat}", "Page assessor gave no answer ({Failure})")], state.Select(kv => (kv.Key, kv.Value)));
    }
}
