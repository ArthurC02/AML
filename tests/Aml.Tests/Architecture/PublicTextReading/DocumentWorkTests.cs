using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Jobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(DocumentWork), typeof(DocumentSweeper))]
public sealed class DocumentWorkTests : DocumentWorkTestBase
{
    [Fact]
    public void The_attempts_of_a_judgment_are_its_queue_s()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Aml.slnx"))) root = root.Parent!;
        var queue = File.ReadAllText(Path.Combine(root.FullName, "deploy", "cloud", "collection.tf")).Split("resource \"google_cloud_tasks_queue\" \"judgments\"")[1].Split("\nresource ")[0];

        Assert.Matches($@"\smax_attempts\s*=\s*{DocumentWork.JudgmentAttempts}\s", queue);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task A_document_is_read_saved_its_facts_written_only_when_kept_and_a_repeat_changes_nothing(bool transient, int facts)
    {
        var order = await SubmittedAsync(transient);
        _cloud.Landed.Clear();

        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 0, 3, Ct));
        string[] expected = transient ? [$"write documents/{Id}.json", $"delete pending/{Id}"] : [$"write documents/{Id}.json", $"write documents/{Id}.json", $"delete pending/{Id}"];
        Assert.Equal(expected, _cloud.Landed.Where(w => !w.StartsWith("read", StringComparison.Ordinal)));
        var state = _cloud.State();
        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 1, 3, Ct));

        Assert.Equal(state, _cloud.State());
        Assert.Equal((1, facts, DocumentStatus.Read), (_fetches, _facts.Count, (await _documents.GetAsync(Id, Ct))!.Status));
        Assert.All(_facts, f => Assert.Equal((Id, Article.Text, T0), f));
    }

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

        var stored = (await _documents.GetAsync(Id, Ct))!;
        Assert.Equal((2, "後到的內文。", T0.AddSeconds(1)), (_fetches, stored.Text, stored.FetchedAt!.Value));
        Assert.Equal([(Id, "後到的內文。", T0.AddSeconds(1))], _facts);
        Assert.False(Marked);
    }

    [Theory]
    [InlineData("HTTP_STATUS:503", "SUCCEEDED ")]
    [InlineData("TIMEOUT", "DEAD_LETTER TIMEOUT")]
    [InlineData("EXCEPTION:InvalidOperationException", "DEAD_LETTER EXCEPTION:InvalidOperationException")]
    public async Task A_failed_attempt_is_retried_under_its_code_and_the_last_one_stores_the_document_failed(string code, string lastCounted)
    {
        using var attempts = new FlowMeasurements("aml.job.attempts");
        var order = await SubmittedAsync();
        _fetch = ct =>
        {
            if (code == "HTTP_STATUS:503") return Task.FromResult(new PageFetch(null, null, null, null, null, code, Retryable: true));
            if (code != "TIMEOUT") throw new InvalidOperationException("reader broke at " + Url);
            _clock.Advance(new BatchOptions().Timeout);
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(Article);
        };

        Assert.Equal(new JobOutcome.Retry(code), await _work.RunAsync(order, 0, 3, Ct));
        Assert.Equal(new JobOutcome.Retry(code), await _work.RunAsync(order, 1, 3, Ct));
        Assert.Equal((DocumentStatus.Pending, true), ((await _documents.GetAsync(Id, Ct))!.Status, Marked));
        Assert.Equal(lastCounted == "SUCCEEDED " ? new JobOutcome.Done() : new JobOutcome.DeadLetter(code), await _work.RunAsync(order, 2, 3, Ct));

        Assert.Equal(["RETRY " + code, "RETRY " + code, lastCounted], Counted(attempts));
        Assert.Equal(new DocumentRecord(Id, Url, DocumentStatus.Failed, T0, code, FetchedAt: _clock.GetUtcNow()), await _documents.GetAsync(Id, Ct));
        Assert.False(Marked);
        Assert.Empty(_facts);
    }

    [Fact]
    public async Task A_model_s_missing_answer_is_retried_and_the_last_attempt_stores_the_reading_without_it()
    {
        var documents = new LocalDocuments(_cloud.Store(), (_, _) => Task.FromResult(Article), _clock, stageReaders: [new FakeStageReader("classifier", LegalStage.Indicted), new FakeStageReader("llm", stage: null)]);
        var work = new DocumentWork(_cloud.Store(), documents.Fetcher, this, new BatchOptions(), _clock);
        var order = await SubmittedAsync();

        Assert.Equal(new JobOutcome.Retry("STAGE_NO_ANSWER"), await work.RunAsync(order, 0, 2, Ct));
        Assert.Equal(new JobOutcome.Done(), await work.RunAsync(order, 1, 2, Ct));

        Assert.Equal(DocumentStatus.Read, (await _documents.GetAsync(Id, Ct))!.Status);
    }

    [Fact]
    public async Task Facts_that_fail_are_retried_without_another_fetch_and_never_fail_the_document()
    {
        using var attempts = new FlowMeasurements("aml.job.attempts");
        var order = await SubmittedAsync();
        _factsFail = new InvalidOperationException("down");

        Assert.Equal(new JobOutcome.Retry("EXCEPTION:InvalidOperationException"), await _work.RunAsync(order, 0, 2, Ct));
        Assert.Equal(new JobOutcome.Retry("EXCEPTION:InvalidOperationException"), await _work.RunAsync(order, 1, 2, Ct));
        Assert.Equal(["RETRY EXCEPTION:InvalidOperationException", "DEAD_LETTER EXCEPTION:InvalidOperationException"], Counted(attempts));
        Assert.Equal((DocumentStatus.Read, true, 1), ((await _documents.GetAsync(Id, Ct))!.Status, Marked, _fetches));

        _factsFail = null;
        _clock.Advance(IDocumentTasks.StrandedAfter);
        Assert.Equal(new DocumentSweep(0, 0, 0), await _sweeper.SweepAsync(Ct));
        _clock.Advance(DocumentReceiver.MaxAge);
        Assert.Equal(new DocumentSweep(1, 0, 0), await _sweeper.SweepAsync(Ct));
        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(order, 0, 2, Ct));
        Assert.Equal((1, 1, false), (_fetches, _facts.Count, Marked));
    }

    [Fact]
    public async Task A_task_of_earlier_work_does_nothing_and_one_with_no_document_yet_is_tried_again()
    {
        var earlier = await SubmittedAsync();
        _clock.Advance(DocumentReceiver.MaxAge);
        await SubmittedAsync();

        Assert.Equal(new JobOutcome.Done(), await _work.RunAsync(earlier, 2, 3, Ct));
        Assert.Equal(new JobOutcome.Retry("DOCUMENT_NOT_WRITTEN"), await _work.RunAsync(earlier with { DocumentId = DocumentId.Of("https://news.example.test/none") }, 2, 3, Ct));

        Assert.Equal((0, DocumentStatus.Pending), (_fetches, (await _documents.GetAsync(Id, Ct))!.Status));
    }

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

        Assert.Equal((DocumentStatus.Pending, true), ((await _documents.GetAsync(Id, Ct))!.Status, Marked));
    }
}
