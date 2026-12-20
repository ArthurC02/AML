using Aml.Core.PublicTextReading.Pages;
using Aml.Hosting.PublicTextReading;
using Aml.Services.Jobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>How the hosts compose and log the page judgment (external-sources.md#page-judgment): the judge registered with
/// the language model unless StageModels:PageJudgment is false, and each judgment and failure logged without text or names.</summary>
[Unit(typeof(StageModelsConfiguration))]
public class PageJudgmentHostingTests
{
    // Keeps each entry's template and state (the logged values by name).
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
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void The_judge_is_registered_with_the_language_model_unless_page_judgment_is_false(string? setting, bool registered)
    {
        var settings = new Dictionary<string, string?> { ["StageModels:LlmUrl"] = "http://ollama.test:11434", ["StageModels:LlmModel"] = "gemma4" };
        if (setting is not null) settings["StageModels:PageJudgment"] = setting;
        var services = new ServiceCollection();

        services.AddStageModels(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new BatchOptions());

        Assert.Equal(registered, services.Any(d => d.ServiceType == typeof(IPageJudge)));
    }

    [Fact]
    public void Without_the_language_model_no_judge_is_registered()
    {
        var services = new ServiceCollection();

        services.AddStageModels(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["StageModels:PageJudgment"] = "true" }).Build(),
            new BatchOptions());

        Assert.DoesNotContain(services, d => d.ServiceType == typeof(IPageJudge));
    }

    private static readonly PageId PageId = PageId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");
    private const string Party = "獨特當事人名稱甲乙丙";

    [Theory]
    [InlineData(true, "JUDGED", "CRIME", "KEY", 1)]
    [InlineData(false, "UNANSWERED", "-", "-", 0)]
    public void A_judgment_is_logged_with_the_page_the_counts_the_codes_and_the_time_and_nothing_else(bool judged, string outcome, string category, string tier, int parties)
    {
        var log = new Capturing();
        var judgment = judged
            ? new PageJudgment(PageJudgmentStatus.Judged, PageCategory.Crime, false, PageTier.Key, [new PageParty(Party, PagePartyKind.Person)], "gemma4:b64492afbfab")
            : new PageJudgment(PageJudgmentStatus.Unanswered, null, false, null, [], "gemma4:b64492afbfab");

        LoggingStageReader.ObservePageJudgments(log)(PageId, 2, judgment, TimeSpan.FromMilliseconds(1234));

        var (level, message, state) = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Information, level);
        Assert.Equal($"Page {PageId} judged: 2 pieces asked, {outcome}, category {category}, tier {tier}, {parties} parties, 1234 ms", message);
        Assert.Equal(
            [("PageId", (object?)PageId.ToString()), ("Pieces", 2), ("Outcome", outcome), ("Category", category), ("Tier", tier), ("Parties", parties), ("ElapsedMs", 1234d),
                ("{OriginalFormat}", "Page {PageId} judged: {Pieces} pieces asked, {Outcome}, category {Category}, tier {Tier}, {Parties} parties, {ElapsedMs:0} ms")],
            state.Select(kv => (kv.Key, kv.Value)));
        Assert.DoesNotContain(Party, message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_judge_failure_is_logged_with_its_kind_only()
    {
        var log = new Capturing();

        LoggingStageReader.ObservePageJudgeFailures(log)("TimeoutException");

        var (level, message, state) = Assert.Single(log.Entries);
        Assert.Equal((LogLevel.Warning, "Page judge gave no answer (TimeoutException)"), (level, message));
        Assert.Equal([("Failure", (object?)"TimeoutException"), ("{OriginalFormat}", "Page judge gave no answer ({Failure})")], state.Select(kv => (kv.Key, kv.Value)));
    }
}
