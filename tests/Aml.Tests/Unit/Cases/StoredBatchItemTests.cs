using System.Text.Json;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseAnalysisJob))]
public sealed class StoredBatchItemTests
{
    // The refusal is a request's (pipeline-api-and-batch.md#unknown-fields): a stored job is read past a field this build does not know.
    [Fact]
    public void A_stored_item_with_an_unknown_field_is_read()
    {
        var item = JsonSerializer.Deserialize<BatchItemRequest>("""{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":"x"},"later":1}""", AmlJson.Options)!;
        Assert.Equal(("s", "t", "x"), (item.SubjectRef, item.TriggerEventId, item.Files["a.txt"]));
    }
}
