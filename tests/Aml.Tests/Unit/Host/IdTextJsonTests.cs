using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Search;

namespace Aml.Tests.Unit.Host;

/// <summary>
/// An id that checks nothing but null text (CaseId, JobId, BatchId, IdempotencyKey, SearchId, LookupId, TriggerEventId, ProfileId) is in the
/// stored and wire JSON exactly the string it replaced: its text as a value or a dictionary key, a null id left out when
/// written and read back as null, and any other token refused.
/// </summary>
[Unit(typeof(AmlJson))]
public class IdTextJsonTests
{
    [Fact]
    public void Each_id_is_written_as_its_text_and_read_back()
    {
        Assert.Equal("\"c-1\"", JsonSerializer.Serialize(new CaseId("c-1"), AmlJson.Options));
        Assert.Equal("\"s-1\"", JsonSerializer.Serialize(new SearchId("s-1"), AmlJson.Options));
        Assert.Equal("\"e-1\"", JsonSerializer.Serialize(new TriggerEventId("e-1"), AmlJson.Options));
        Assert.Equal(new CaseId("c-1"), JsonSerializer.Deserialize<CaseId>("\"c-1\"", AmlJson.Options));
        Assert.Equal(new SearchId("s-1"), JsonSerializer.Deserialize<SearchId>("\"s-1\"", AmlJson.Options));
        Assert.Equal(new TriggerEventId("e-1"), JsonSerializer.Deserialize<TriggerEventId>("\"e-1\"", AmlJson.Options));
        Assert.Equal("[\"j-1\",\"b-1\",\"k-1\"]", JsonSerializer.Serialize<object[]>([new JobId("j-1"), new BatchId("b-1"), new IdempotencyKey("k-1")], AmlJson.Options));
        Assert.Equal(new IdempotencyKey("k-1"), JsonSerializer.Deserialize<IdempotencyKey>("\"k-1\"", AmlJson.Options));
        Assert.Equal("\"p-1\"", JsonSerializer.Serialize(new ProfileId("p-1"), AmlJson.Options));
        Assert.Equal(new ProfileId("p-1"), JsonSerializer.Deserialize<ProfileId>("\"p-1\"", AmlJson.Options));
        Assert.Equal("\"l-1\"", JsonSerializer.Serialize(new LookupId("l-1"), AmlJson.Options));
        Assert.Equal(new LookupId("l-1"), JsonSerializer.Deserialize<LookupId>("\"l-1\"", AmlJson.Options));
    }

    private sealed record Payload(JobId JobId, BatchId BatchId);

    [Fact]
    public void A_null_id_is_left_out_when_written() =>
        Assert.Equal("""{"batchId":"b-1"}""", JsonSerializer.Serialize(new Payload(null!, new BatchId("b-1")), AmlJson.Options));

    // A payload's null or missing id reads as null, as the string did, so the handler's check can dead-letter it.
    [Theory]
    [InlineData("""{"jobId":null,"batchId":"b-1"}""")]
    [InlineData("""{"batchId":"b-1"}""")]
    public void A_null_or_missing_id_in_a_payload_reads_as_null(string json) =>
        Assert.Equal(new Payload(null!, new BatchId("b-1")), JsonSerializer.Deserialize<Payload>(json, AmlJson.Options));

    [Fact]
    public void An_id_is_never_made_from_null_text()
    {
        Assert.Throws<ArgumentNullException>(() => new CaseId(null!));
        Assert.Throws<ArgumentNullException>(() => new JobId(null!));
        Assert.Throws<ArgumentNullException>(() => new BatchId(null!));
        Assert.Throws<ArgumentNullException>(() => new IdempotencyKey(null!));
        Assert.Throws<ArgumentNullException>(() => new SearchId(null!));
        Assert.Throws<ArgumentNullException>(() => new TriggerEventId(null!));
        Assert.Throws<ArgumentNullException>(() => new ProfileId(null!));
        Assert.Throws<ArgumentNullException>(() => new LookupId(null!));
    }

    [Fact]
    public void An_id_as_a_dictionary_key_is_its_text()
    {
        var byId = new Dictionary<CaseId, int> { [new CaseId("c-1")] = 1 };
        var json = JsonSerializer.Serialize(byId, AmlJson.Options);

        Assert.Equal("""{"c-1":1}""", json);
        Assert.Equal(byId, JsonSerializer.Deserialize<Dictionary<CaseId, int>>(json, AmlJson.Options));
    }

    [Fact]
    public void A_token_that_is_no_string_is_refused() =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SearchId>("7", AmlJson.Options));
}
