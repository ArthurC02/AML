using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Resilience.Cases;

[Resilience(typeof(CaseService))]
public sealed class StageReadingsPortRetryTests : ServiceTestBase
{
    private static CaseInput Input() => TxtCaseReader.ReadFiles(GoldenCaseFiles.Read("GC-02"));

    [Fact]
    public async Task A_reading_with_a_missing_model_answer_is_not_written_when_the_caller_retries()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = TestCases.Service(_cases, new ManualTimeProvider(T0), new FakeStageReader(StageReaderNames.LanguageModel, stage: null));
        var attempt = new JobAttempt(new("j-1"), "", LastAttempt: false, T0, () => Task.CompletedTask, "test-worker");

        await Assert.ThrowsAsync<StageAnswerMissingException>(() =>
            service.CreateAsync("s-missing", new TriggerEventId("e-missing"), Input(), ct, caseId: new CaseId("c-missing"), attempt: attempt));

        Assert.Equal(0, (await _cases.GetAsync(new CaseId("c-missing"), ct))!.CurrentRevision);
    }
}
