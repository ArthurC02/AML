using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.StageReadingWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformNewsStageReadings))]
public class PlatformNewsStageRefusalTests
{
    private const string Empty = $"[{NoDigest},{NoDigest}],[{NoDigest}]";

    [Theory]
    [InlineData($$"""{"schemaVersion":3,"readings":[{{Row}},{{Row}}],"digests":[{{Empty}}]}""", "schemaVersion 3")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}}],"digests":[{{Empty}}]}""", "1 readings and 2 digest lists for 2 items")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}],"digests":[[{{NoDigest}}],[{{NoDigest}}]]}""", "1 digests for the 2 texts of item 0")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}],"digests":[[{{NoDigest}},{{NoDigest}}],null]}""", "no valid value at $.digests[1]")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}]}""", "no valid value at $")]
    [InlineData($$"""{"schemaVersion":2,"readings":[{{Row}},{{Row}}],"digests":[[null,{{NoDigest}}],[{{NoDigest}}]]}""", "no valid value at $.digests[0][0]")]
    [InlineData($$"""{"schemaVersion":2,"readings":[null,{{Row}}],"digests":[{{Empty}}]}""", "no valid value at $.readings[0]")]
    public Task An_answer_of_another_schema_or_count_is_refused(string answer, string message) => RefusedAsync(answer, message);

    [Theory]
    [InlineData("\"stage\":\"CONVICTED\",\"basis\"", "\"stage\":\"PAROLED\",\"basis\"", "$.readings[1].stage.")]
    [InlineData("\"reasonCodes\":[\"STAGE_READERS_DISAGREE\"],", "", "$.readings[1].")]
    [InlineData("[\"STAGE_READERS_DISAGREE\"]", "[\"MADE_UP\"]", "$.readings[1].reasonCodes[0]")]
    [InlineData("[\"STAGE_READERS_DISAGREE\"]", "[\"STAGE_READERS_DISAGREE\",\"DOCUMENT_STAGE_NOT_READ\"]", "$.readings[1].reasonCodes[1]")]
    [InlineData(""","relevance":{"datelineStatesJurisdiction":true,"mentionsPredicateOffence":true,"namedInNonPredicateConduct":false}""", "", "$.readings[1].")]
    [InlineData("\"mentionsPredicateOffence\":true,", "", "$.readings[1].relevance.")]
    [InlineData("\"mentionsPredicateOffence\":true,", "\"mentionsPredicateOffence\":\"yes\",", "$.readings[1].relevance.mentionsPredicateOffence.")]
    [InlineData("{\"reader\":\"llm\"}", "{\"stage\":\"CONVICTED\"}", "$.readings[1].stageReaders[1].")]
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
    [InlineData("\"match\":\"PROFILE_NAME\",", "", ".people[0].")]
    [InlineData("{\"name\":\"Chang Wen-hua\",\"match\"", "{\"name\":\"Wang Da-ming\",\"match\"", ".people[0].name")]
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":\"1\",\"identifiers\":[{", ".people[0].mentions")]
    [InlineData("\"mentions\":1,\"identifiers\":[{", "\"mentions\":0,\"identifiers\":[{", ".people[0].mentions")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted.\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua wasX\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"…\"", ".events[0].quote")]
    [InlineData("\"quote\":\"Chang Wen-hua was…\"", "\"quote\":\"Chang Wen-hua was acquitted…\"", ".events[0].quote")]
    [InlineData("\"actor\":\"Chang Wen-hua\"", "\"actor\":\"Wang Da-ming\"", ".events[0].actor")]
    [InlineData("{\"name\":\"Chang Wen-hua\",\"otherForms\":[]", "{\"name\":\"Wang Da-ming\",\"otherForms\":[\"Chang Wen-hua\"]", ".model.entities[0].name")]
    [InlineData("\"otherForms\":[]", "\"otherForms\":[\"Wang\"]", ".model.entities[0].otherForms[0]")]
    [InlineData("\"profileName\":true,\"mentions\":1", "\"profileName\":true,\"mentions\":0", ".model.entities[0].mentions")]
    [InlineData("\"probability\":0.91,", "", ".model.entities[0].events[0].")]
    [InlineData("\"probability\":0.91", "\"probability\":1.5", ".model.entities[0].events[0].probability")]
    [InlineData("\"probability\":0.91", "\"probability\":-0.1", ".model.entities[0].events[0].probability")]
    [InlineData("\"quote\":\"Chang Wen-hua was convicted.\"", "\"quote\":\"Chang Wen-hua was fined.\"", ".model.entities[0].events[0].quote")]
    public Task A_digest_the_contract_does_not_allow_refuses_the_answer(string part, string replacement, string at)
    {
        Assert.Contains(part, Digest, StringComparison.Ordinal);
        return RefusedAsync(Answer(digest: Digest.Replace(part, replacement, StringComparison.Ordinal)), "$.digests[1][0]" + at);
    }

    [Theory]
    [InlineData("Chang Wen-hua was convicted.", true)]
    [InlineData("Chang Wen-hua ran a fraud.", false)]
    public async Task A_fact_whose_sentence_is_not_in_the_text_refuses_the_answer(string quote, bool inText)
    {
        var facts = $$$""","articleFacts":{"version":"v","facts":[{"kind":"DEED_METHOD","quote":"{{{quote}}}"}],"dropped":[{"reason":"NOT_IN_TEXT","count":2}]}}""";
        var answer = Answer(digest: Digest[..^1] + facts);

        if (!inText) await RefusedAsync(answer, "$.digests[1][0].articleFacts.facts[0].quote");
        else Assert.Equal(quote, Assert.Single(Assert.Single((await AskAsync(answer))["P-1"].Digests!).ArticleFacts!.Facts).Quote);
    }

    [Fact]
    public async Task A_field_added_for_another_caller_is_ignored()
    {
        var added = Answer(Row[..^1] + ""","products":["fund"]}""", Digest[..^1] + ""","products":[{"code":"F-1"}]}""");

        Assert.Equal(System.Text.Json.JsonSerializer.Serialize((await AskAsync(Answer()))["P-1"]), System.Text.Json.JsonSerializer.Serialize((await AskAsync(added))["P-1"]));
    }

    [Fact]
    public Task A_month_that_is_none_refuses_the_answer() =>
        RefusedAsync(Answer(digest: Digest.Replace("\"month\":5", "\"month\":13", StringComparison.Ordinal)), "a value out of its range");
}
