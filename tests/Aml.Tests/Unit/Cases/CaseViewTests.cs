using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;

namespace Aml.Tests.Unit.Cases;

/// <summary>A Case without an effective revision leaves effective out of its detail.</summary>
[Unit(typeof(CaseViews))]
public class CaseViewTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_case_without_an_effective_revision_leaves_effective_out()
    {
        var c = new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 0, null, T0, T0);
        var json = JsonSerializer.SerializeToElement(new CaseDetail(c, null, "/api/v1/cases/c1/revisions"), AmlJson.Options);
        Assert.Equal(["case", "revisions"], json.EnumerateObject().Select(p => p.Name));
    }

}
