using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Host;

/// <summary>
/// A stored result read back (pipeline-api-and-batch.md#persistence): an enum it must hold (an identity decision, an
/// evidence's comparison status or direction) that is missing fails the read instead of reading as the enum's first value
/// (NO_MATCH, EXACT, PREREQUISITE); an evidence's sources written and read back.
/// </summary>
[Unit(typeof(AmlJson))]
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
        var node = JsonNode.Parse(JsonSerializer.Serialize(Result, AmlJson.Options))!.AsObject();
        var parts = path.Split('.');
        var parent = parts[..^1].Aggregate(node, (o, p) => o[p]!.AsObject());
        Assert.True(parent.Remove(parts[^1]));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<IdentityResult>(node.ToJsonString(), AmlJson.Options));
    }

    // The stored and returned JSON: sources as an array of ids, left out when null.
    [Fact]
    public void An_evidence_round_trips_with_and_without_its_sources()
    {
        var with = new Evidence(EvidenceGroup.StatedGender, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsGenderDifference, "新聞所載性別 女", ["DJ:1#news", "PAGE-1"]);
        var json = JsonSerializer.Serialize(with, AmlJson.Options);
        Assert.Contains("\"sources\":[\"DJ:1#news\",\"PAGE-1\"]", json, StringComparison.Ordinal);
        Assert.Equal(with, JsonSerializer.Deserialize<Evidence>(json, AmlJson.Options));

        var without = with with { Sources = null };
        var plain = JsonSerializer.Serialize(without, AmlJson.Options);
        Assert.DoesNotContain("sources", plain, StringComparison.Ordinal);
        Assert.Equal(without, JsonSerializer.Deserialize<Evidence>(plain, AmlJson.Options));
    }
}
