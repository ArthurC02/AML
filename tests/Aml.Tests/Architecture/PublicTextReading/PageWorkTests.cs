using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.GoogleCloud.Pages;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Pages;

namespace Aml.Tests.Architecture.PublicTextReading;

/// <summary>A page task's attempts and the sweep (cloud-platform.md#state): what is retried and under which code, what the last
/// attempt stores, a delivery repeated or at the same time, and the markers left behind.</summary>
[Architecture(typeof(PageWork), typeof(PageSweeper))]
public sealed class PageWorkTests : IDisposable, IFactStore
{
    private const string Url = "https://news.example.test/a/1";
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
    private static readonly PageId Id = PageId.Of(Url);
    private static readonly PageFetch Article = new(Url, "text/html", "h", "標題", "被告王大明涉嫌詐欺，遭臺北地檢署提起公訴。");

    private readonly ManualTimeProvider _clock = new(T0);
    private readonly CloudStandIn _cloud;
    private readonly LocalPages _pages;
    private readonly PageWork _work;
    private readonly PageSweeper _sweeper;
    private readonly List<(PageId PageId, string? Text, DateTimeOffset ReadAt)> _facts = [];
    private Func<CancellationToken, Task<PageFetch>> _fetch = _ => Task.FromResult(Article);
    private int _fetches;
    private Exception? _factsFail;

    public PageWorkTests()
    {
        _cloud = new(_clock);
        var store = _cloud.Store();
        _pages = new(store, (_, ct) => { _fetches++; return _fetch(ct); }, _clock);
        _work = new(_cloud.WorkStore(), _pages.Fetcher, this, new BatchOptions(), _clock);
        _sweeper = new(store, _clock);
    }

    public void Dispose() => _cloud.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    Task IFactStore.AppendAsync(PageRecord page, DateTimeOffset readAt, CancellationToken ct)
    {
        if (_factsFail is not null) throw _factsFail;
        _facts.Add((page.PageId, page.Text, readAt));
        return Task.CompletedTask;
    }

    Task IFactStore.RemoveAsync(PageRecord page, DateTimeOffset removedAt, CancellationToken ct) => throw new NotSupportedException();

    private async Task<PageTaskOrder> SubmittedAsync(bool transient = false)
    {
        await _pages.SubmitAsync([Url], transient, Ct);
        return CloudStandIn.OrderOf(_cloud.Tasks.Values.Last());
    }

    private static IEnumerable<string> Counted(FlowMeasurements attempts) => attempts.Seen.Select(a => $"{a.Tags["outcome"]} {a.Tags.GetValueOrDefault("error_code")}");

    private bool Marked => _cloud.Names.Contains("pending/" + Id);

    // Told fewer than the queue makes, a judgment would be failed too early; told more, never.
    [Fact]
    public void The_attempts_of_a_judgment_are_its_queue_s()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent!;
        var queue = File.ReadAllText(Path.Combine(root.FullName, "deploy", "cloud", "collection.tf")).Split("resource \"google_cloud_tasks_queue\" \"judgments\"")[1].Split("\nresource ")[0];

        Assert.Matches($@"\smax_attempts\s*=\s*{PageWork.JudgmentAttempts}\s", queue);
    }

    // Every step once, the facts after the page and before the marker goes; delivered again, nothing is done or changed.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task A_page_is_read_saved_its_facts_written_only_when_kept_and_a_repeat_changes_nothing(bool transient, int facts)
    {
        var order = await SubmittedAsync(transient);
        _cloud.Landed.Clear();

        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 0, 3, Ct));
        string[] expected = transient ? [$"write pages/{Id}.json", $"delete pending/{Id}"] : [$"write pages/{Id}.json", $"write pages/{Id}.json", $"delete pending/{Id}"];
        Assert.Equal(expected, _cloud.Landed.Where(w => !w.StartsWith("read", StringComparison.Ordinal)));
        var state = _cloud.State();
        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 1, 3, Ct));

        Assert.Equal(state, _cloud.State());
        Assert.Equal((1, facts, PageStatus.Read), (_fetches, _facts.Count, (await _pages.GetAsync(Id, Ct))!.Status));
        Assert.All(_facts, f => Assert.Equal((Id, Article.Text, T0), f));
    }

    // The second delivery comes while the first fetches: both fetch, one reading is stored, and the facts are that reading's.
    [Fact]
    public async Task Two_deliveries_at_once_store_one_reading_and_its_facts()
    {
        var order = await SubmittedAsync();
        _fetch = async _ =>
        {
            _fetch = _ => Task.FromResult(Article with { Text = "後到的內文。" });
            _clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 0, 3, Ct));
            _clock.Advance(TimeSpan.FromSeconds(1));
            return Article;
        };

        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 0, 3, Ct));

        var stored = (await _pages.GetAsync(Id, Ct))!;
        Assert.Equal((2, "後到的內文。", T0.AddSeconds(1)), (_fetches, stored.Text, stored.FetchedAt!.Value));
        Assert.Equal([(Id, "後到的內文。", T0.AddSeconds(1))], _facts);
        Assert.False(Marked);
    }

    // The codes are the dead-lettered job's (external-sources.md#received-url-source-2). Before the last attempt the page stays
    // PENDING; the last one stores it FAILED and ends the task. A last fetch's own answer is stored as PageFetcher stores it.
    // Each attempt is counted as the job table's worker counts one.
    [Theory]
    [InlineData("HTTP_STATUS:503", "SUCCEEDED ")]
    [InlineData("TIMEOUT", "DEAD_LETTER TIMEOUT")]
    [InlineData("EXCEPTION:InvalidOperationException", "DEAD_LETTER EXCEPTION:InvalidOperationException")]
    public async Task A_failed_attempt_is_retried_under_its_code_and_the_last_one_stores_the_page_failed(string code, string lastCounted)
    {
        using var attempts = new FlowMeasurements("aml.job.attempts");
        var order = await SubmittedAsync();
        _fetch = ct =>
        {
            if (code == "HTTP_STATUS:503") return Task.FromResult(new PageFetch(null, null, null, null, null, code, Transient: true));
            if (code != "TIMEOUT") throw new InvalidOperationException("reader broke at " + Url);
            _clock.Advance(new BatchOptions().Timeout);
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Article);
        };

        Assert.Equal(new JobOutcome.Retry(code), await _work.RunAsync(order, 0, 3, Ct));
        Assert.Equal(new JobOutcome.Retry(code), await _work.RunAsync(order, 1, 3, Ct));
        Assert.Equal((PageStatus.Pending, true), ((await _pages.GetAsync(Id, Ct))!.Status, Marked));
        Assert.Equal(lastCounted == "SUCCEEDED " ? new JobOutcome.Done() : new JobOutcome.DeadLetter(code), await _work.RunAsync(order, 2, 3, Ct));

        Assert.Equal(["RETRY " + code, "RETRY " + code, lastCounted], Counted(attempts));
        Assert.Equal(new PageRecord(Id, Url, PageStatus.Failed, T0, code, FetchedAt: _clock.GetUtcNow()), await _pages.GetAsync(Id, Ct));
        Assert.False(Marked);
        Assert.Empty(_facts);
    }

    private sealed class Answer(string name, LegalStage? stage) : IStageReader
    {
        public string Name => name;

        public StageAnswer? Read(string text, IReadOnlyList<string> names) => stage is { } s ? new StageAnswer(s) : null;
    }

    [Fact]
    public async Task A_model_s_missing_answer_is_retried_and_the_last_attempt_stores_the_reading_without_it()
    {
        var pages = new LocalPages(_cloud.Store(), (_, _) => Task.FromResult(Article), _clock, stageReaders: [new Answer("classifier", LegalStage.Indicted), new Answer("llm", null)]);
        var work = new PageWork(_cloud.Store(), pages.Fetcher, this, new BatchOptions(), _clock);
        var order = await SubmittedAsync();

        Assert.Equal(new JobOutcome.Retry("STAGE_NO_ANSWER"), await work.RunAsync(order, 0, 2, Ct));
        Assert.Equal(new JobOutcome.Done(), await work.RunAsync(order, 1, 2, Ct));

        Assert.Equal(PageStatus.Read, (await _pages.GetAsync(Id, Ct))!.Status);
    }

    // The page is stored; only its facts are owed. No attempt fetches again, and the last one leaves the page READ and its marker,
    // by which the sweep comes back.
    [Fact]
    public async Task Facts_that_fail_are_retried_without_another_fetch_and_never_fail_the_page()
    {
        using var attempts = new FlowMeasurements("aml.job.attempts");
        var order = await SubmittedAsync();
        _factsFail = new InvalidOperationException("down");

        Assert.Equal(new JobOutcome.Retry("EXCEPTION:InvalidOperationException"), await _work.RunAsync(order, 0, 2, Ct));
        Assert.Equal(new JobOutcome.Retry("EXCEPTION:InvalidOperationException"), await _work.RunAsync(order, 1, 2, Ct));
        Assert.Equal(["RETRY EXCEPTION:InvalidOperationException", "DEAD_LETTER EXCEPTION:InvalidOperationException"], Counted(attempts));
        Assert.Equal((PageStatus.Read, true, 1), ((await _pages.GetAsync(Id, Ct))!.Status, Marked, _fetches));

        _factsFail = null;
        _clock.Advance(IPageTasks.StrandedAfter);
        Assert.Equal(new PageSweep(0, 0, 0), await _sweeper.SweepAsync(Ct)); // the spent task's name is taken for a day
        _clock.Advance(PageReceiver.MaxAge);
        Assert.Equal(new PageSweep(1, 0, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 0, 2, Ct));
        Assert.Equal((1, 1, false), (_fetches, _facts.Count, Marked));
    }

    // A task of the day before, delivered after the page was submitted again, leaves the page to the new day's task.
    [Fact]
    public async Task A_task_of_earlier_work_does_nothing_and_one_with_no_page_yet_is_tried_again()
    {
        var earlier = await SubmittedAsync();
        _clock.Advance(PageReceiver.MaxAge);
        await SubmittedAsync();

        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(earlier, 2, 3, Ct));
        Assert.Equal(new JobOutcome.Retry("PAGE_NOT_WRITTEN"), await _work.RunAsync(earlier with { PageId = PageId.Of("https://news.example.test/none") }, 2, 3, Ct));

        Assert.Equal((0, PageStatus.Pending), (_fetches, (await _pages.GetAsync(Id, Ct))!.Status));
    }

    // The host stops: no outcome is stored, even on the last attempt.
    [Fact]
    public async Task The_caller_s_own_cancellation_passes_and_stores_nothing()
    {
        using var attempts = new FlowMeasurements("aml.job.attempts");
        var order = await SubmittedAsync();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        _fetch = async ct =>
        {
            await stopping.CancelAsync();
            ct.ThrowIfCancellationRequested();
            return Article;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _work.RunAsync(order, 2, 3, stopping.Token));
        Assert.Equal(["RELEASED "], Counted(attempts));

        Assert.Equal((PageStatus.Pending, true), ((await _pages.GetAsync(Id, Ct))!.Status, Marked));
    }

    // Five minutes' grace; then a task that exists is not made again, one that is missing is, no page read for it; a page over a
    // day PENDING is FAILED.
    [Fact]
    public async Task The_sweep_makes_a_missing_task_after_the_grace_from_its_listing_alone_and_fails_a_page_pending_over_a_day()
    {
        using var attempts = new FlowMeasurements("aml.job.attempts");
        await SubmittedAsync();
        _cloud.Tasks.Clear();
        _clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.Equal(new PageSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        _cloud.Landed.Clear();
        Assert.Equal(new PageSweep(1, 0, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(new PageSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(["list transient/", "list pending/", "task", "list transient/", "list pending/", "task"], _cloud.Landed);

        _clock.Advance(PageReceiver.MaxAge - IPageTasks.StrandedAfter);
        Assert.Equal(new PageSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        Assert.Empty(attempts.Seen);
        Assert.Equal(new PageSweep(0, 1, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(["DEAD_LETTER LEASE_EXPIRED"], Counted(attempts));

        Assert.Equal(new PageRecord(Id, Url, PageStatus.Failed, T0, "LEASE_EXPIRED", FetchedAt: _clock.GetUtcNow()), await _pages.GetAsync(Id, Ct));
        Assert.False(Marked);
    }

    // Three markers with nothing behind them (more than one listing page): a page that ended, and two never written.
    [Fact]
    public async Task The_sweep_deletes_a_marker_whose_page_is_finished_after_a_day_and_one_with_no_page_after_a_week()
    {
        var order = await SubmittedAsync();
        _cloud.First = ("delete pending/", () => { _cloud.ChangesLeft = 0; return Task.CompletedTask; });
        Assert.IsType<JobOutcome.Retry>(await _work.RunAsync(order, 0, 3, Ct));
        foreach (var url in new[] { "https://news.example.test/a/2", "https://news.example.test/a/3" })
        {
            _cloud.ChangesLeft = 1;
            await Assert.ThrowsAsync<InvalidOperationException>(() => _pages.SubmitAsync([url], transient: false, Ct));
        }
        _cloud.ChangesLeft = null;
        Assert.Equal(3, _cloud.Names.Count(n => n.StartsWith("pending/", StringComparison.Ordinal)));

        _clock.Advance(PageReceiver.MaxAge - TimeSpan.FromTicks(1));
        Assert.Equal(new PageSweep(2, 0, 0), await _sweeper.SweepAsync(Ct)); // no page is read, so the two with none get a task
        _clock.Advance(TimeSpan.FromTicks(2));
        Assert.Equal(new PageSweep(0, 0, 1), await _sweeper.SweepAsync(Ct));
        _clock.Advance(CloudPageStore.AbandonedAfter - TimeSpan.FromTicks(1));
        Assert.Equal(new PageSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(new PageSweep(0, 0, 2), await _sweeper.SweepAsync(Ct));

        Assert.Equal([$"pages/{Id}.json"], _cloud.Names);
    }

    // Objects no page wrote, under the names the listings read: left alone and counted, and the rest is done.
    [Fact]
    public async Task A_stray_object_is_counted_and_stops_no_sweep_and_no_submit()
    {
        await SubmittedAsync(transient: true);
        _cloud.Tasks.Clear();
        string[] strays = ["pending/", "pending/notes.txt", "transient/20261101-notes.txt"];
        foreach (var stray in strays) _cloud.Put(stray);
        _clock.Advance(IPageTasks.StrandedAfter);

        Assert.Equal(new PageSweep(1, 0, 0, Skipped: 3), await _sweeper.SweepAsync(Ct));
        Assert.Equal(PageStatus.Pending, Assert.Single(await _pages.SubmitAsync([Url], transient: false, Ct)).Status);

        Assert.Subset(_cloud.Names.ToHashSet(), strays.ToHashSet());
    }
}
