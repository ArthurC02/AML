using Aml.Infra.Platform;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.StageReadingWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageRefusalTests
{
    private const string Empty = $"[{NoDigest},{NoDigest}],[{NoDigest}]";

    [Theory]
    [InlineData($$"""{"schemaVersion":3,"readings":[{{Row}},{{Row}}],"digests":[{{Empty}}]}""", "schemaVersion 3")]
    [InlineData($$"""{"schemaVersion":1,"readings":[{{Row}},{{Row}}],"digests":[{{Empty}}]}""", "no valid schemaVersion")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}}],"digests":[{{Empty}}]}""", "1 readings and 2 digest lists for 2 items")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}],"digests":[[{{NoDigest}}],[{{NoDigest}}]]}""", "1 digests for the 2 texts of item 0")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}],"digests":[[{{NoDigest}},{{NoDigest}}],null]}""", "0 digests for the 1 texts of item 1")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}]}""", "lacks a valid $.digests")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}],"digests":[[null,{{NoDigest}}],[{{NoDigest}}]]}""", "no valid value at $.digests[0][0]")]
    [InlineData($$"""{"schemaVersion":2,"readings":[null,{{Row}}],"digests":[{{Empty}}]}""", "no valid value at $.readings[0]")]
    public Task An_answer_of_another_schema_or_count_is_refused(string answer, string message) => RefusedAsync(answer, message);

    [Theory]
    [InlineData("\"stage\":\"CONVICTED\",\"basis\"", "\"stage\":\"PAROLED\",\"basis\"", "Reading 1 of the platform's answer lacks a valid stage.")]
    [InlineData("\"stage\":\"CONVICTED\",\"basis\"", "\"stage\":\"CONVICTED\",\"Stage\":\"ACQUITTED\",\"basis\"", "The platform's answer lacks a valid $.readings[1].stage.")]
    [InlineData("\"reasonCodes\":[\"STAGE_READERS_DISAGREE\"],", "", "Reading 1 of the platform's answer lacks a valid reasonCodes.")]
    [InlineData("[\"STAGE_READERS_DISAGREE\"]", "[\"MADE_UP\"]", "$.readings[1].reasonCodes[0]")]
    [InlineData("[\"STAGE_READERS_DISAGREE\"]", "[\"STAGE_READERS_DISAGREE\",\"DOCUMENT_STAGE_NOT_READ\"]", "$.readings[1].reasonCodes[1]")]
    [InlineData(""","relevance":{"datelineStatesJurisdiction":true,"mentionsPredicateOffence":true,"namedInNonPredicateConduct":false}""", "", "Reading 1 of the platform's answer lacks a valid relevance.")]
    [InlineData("\"mentionsPredicateOffence\":true,", "", "Reading 1 of the platform's answer lacks a valid relevance.mentionsPredicateOffence.")]
    [InlineData("\"mentionsPredicateOffence\":true,", "\"mentionsPredicateOffence\":\"yes\",", "Reading 1 of the platform's answer lacks a valid relevance.mentionsPredicateOffence.")]
    [InlineData("{\"reader\":\"llm\"}", "{\"stage\":\"CONVICTED\"}", "Reading 1 of the platform's answer lacks a valid stageReaders[].reader.")]
    public Task A_reading_the_contract_does_not_allow_refuses_the_answer(string part, string replacement, string message)
    {
        Assert.Contains(part, Row, StringComparison.Ordinal);
        return RefusedAsync(Answer(Row.Replace(part, replacement, StringComparison.Ordinal)), message);
    }

    [Theory]
    [InlineData("""{"reader":"rules","stage":"CONVICTED, INDICTED"}""", "stage")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED","stage":"INDICTED"}""", "")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was acquitted","quoteInText":true}""", "quote")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quoteInText":true}""", "quote")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was convicted","item":2}""", "item")]
    [InlineData("""{"reader":"llm","stage":"CONVICTED","quote":"was convicted","item":0}""", "item")]
    [InlineData("""{"reader":"oracle","stage":"CONVICTED"}""", "reader")]
    [InlineData("""{"reader":"rules","stage":"CONVICTED","basis":"MADE_UP"}""", "basis")]
    [InlineData("""{"reader":"second-look","stage":"CONVICTED","pattern":"MADE_UP"}""", "pattern")]
    [InlineData("""{"reader":"second-look","stage":"CONVICTED","outcome":"STAGE_KEYWORD"}""", "outcome")]
    public Task A_stage_reader_the_reading_cannot_have_given_refuses_the_answer(string reader, string field) =>
        RefusedAsync(Answer(Row.Replace(Readers, $"[{reader}]", StringComparison.Ordinal)), $"$.readings[1].stageReaders[0]{(field.Length == 0 ? "" : "." + field)}");

    [Theory]
    [InlineData("\"people\":[{", "\"people\":[null,{", ".people[0]")]
    [InlineData("\"match\":\"PROFILE_NAME\",", "", ".people[0].match")]
    [InlineData("{\"name\":\"Chang Wen-hua\",\"match\"", "{\"name\":\"Wang Da-ming\",\"match\"", ".people[0].name")]
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":\"1\",\"identifiers\":[{", ".people[0].mentions")]
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":0,\"identifiers\":[{", ".people[0].mentions")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted.\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua wasX\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"…\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted…\"", ".events[0].quote")]
    [InlineData("\"actor\":\"Chang Wen-hua\"", "\"actor\":\"Wang Da-ming\"", ".events[0].actor")]
    [InlineData("\"model\":{", "\"Model\":{", "")]
    [InlineData("{\"name\":\"Chang Wen-hua\",\"otherForms\":[]", "{\"name\":\"Wang Da-ming\",\"otherForms\":[\"Chang Wen-hua\"]", ".model.entities[0].name")]
    [InlineData("\"otherForms\":[]", "\"otherForms\":[\"Wang\"]", ".model.entities[0].otherForms[0]")]
    [InlineData("\"profileName\":true,\"mentions\":1", "\"profileName\":true,\"mentions\":0", ".model.entities[0].mentions")]
    [InlineData("\"probability\":0.91,", "", ".model.entities[0].events[0].probability")]
    [InlineData("\"probability\":0.91", "\"probability\":1.5", ".model.entities[0].events[0].probability")]
    [InlineData("\"probability\":0.91", "\"probability\":-0.1", ".model.entities[0].events[0].probability")]
    [InlineData("\"quote\":\"Chang Wen-hua was convicted.\"", "\"quote\":\"Chang Wen-hua was fined.\"", ".model.entities[0].events[0].quote")]
    public Task A_digest_the_contract_does_not_allow_refuses_the_answer(string part, string replacement, string at)
    {
        Assert.Contains(part, Digest, StringComparison.Ordinal);
        return RefusedAsync(Answer(digest: Digest.Replace(part, replacement, StringComparison.Ordinal)), "$.digests[1][0]" + at);
    }

    [Fact]
    public Task A_month_that_is_none_refuses_the_answer() =>
        RefusedAsync(Answer(digest: Digest.Replace("\"month\":5", "\"month\":13", StringComparison.Ordinal)), "a value out of its range");

    [Fact]
    public void A_null_entry_of_a_map_is_named_by_its_key()
    {
        Assert.Equal("$[b]", PlatformAnswer.Invalid(new Dictionary<string, string?> { ["a"] = "x", ["b"] = null }));
        Assert.Equal("$.m[k][1]", PlatformAnswer.Invalid(new Dictionary<string, List<string?>> { ["k"] = ["x", null] }, "$.m"));
        Assert.Null(PlatformAnswer.Invalid(new Dictionary<string, string> { ["a"] = "x" }));
    }
}
