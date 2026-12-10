using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// A stored result read back (pipeline-api-and-batch.md#persistence): an enum it must hold (an identity decision, an
/// evidence's comparison status or direction) that is missing fails the read instead of reading as the enum's first value
/// (NO_MATCH, EXACT, PREREQUISITE).
/// </summary>
public class StoredEnumTests
{
    private static readonly IdentityResult Result = new(
        new Dictionary<EvidenceGroup, Evidence> { [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Exact) },
        null, Stage3Rows.NoSupport, IdentityDecision.Review, [ReasonCodes.NoNonPrerequisiteSupport]);

    [Theory]
    [InlineData("decision")]
    [InlineData("evidence.NAME.status")]
    [InlineData("evidence.NAME.direction")]
    public void A_missing_required_enum_fails_the_read(string path)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(Result, CaseJson.Options))!.AsObject();
        var parts = path.Split('.');
        var parent = parts[..^1].Aggregate(node, (o, p) => o[p]!.AsObject());
        Assert.True(parent.Remove(parts[^1]));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<IdentityResult>(node.ToJsonString(), CaseJson.Options));
    }
}
