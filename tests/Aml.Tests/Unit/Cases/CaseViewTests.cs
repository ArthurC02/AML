using System.Text.Json;
using Aml.Core.Cases.State;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseViews))]
public class CaseViewTests
{
    [Fact]
    public void A_case_without_an_effective_revision_leaves_effective_out()
    {
        var json = JsonSerializer.SerializeToElement(new CaseDetail(CaseRevisions.Opened("c1"), null, "/api/v1/cases/c1/revisions"), AmlJson.Options);
        Assert.Equal(["case", "revisions"], json.EnumerateObject().Select(p => p.Name));
    }

}
