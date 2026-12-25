using System.Text.Json;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseAnalysisJob))]
public sealed class StoredBatchItemTests
{
    [Fact]
    public void A_stored_item_with_an_unknown_field_is_read()
    {
        var item = JsonSerializer.Deserialize<BatchItemRequest>("""{"subjectRef":"s","triggerEventId":"t","files":{"a.txt":"x"},"later":1}""", AmlJson.Options)!;
        Assert.Equal(("s", "t", "x"), (item.SubjectRef, item.TriggerEventId, item.Files["a.txt"]));
    }
}
