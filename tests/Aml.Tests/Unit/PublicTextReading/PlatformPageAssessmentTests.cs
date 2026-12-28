using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformDocuments), typeof(PageAssessment))]
public class PlatformPageAssessmentTests
{
    private const string Wang = """{"name":"張文華","kind":"PERSON"}""";

    private static JsonObject Assessed(JsonObject document, string assessment)
    {
        var node = JsonNode.Parse(assessment.Replace("{wang}", Wang, StringComparison.Ordinal))!.AsObject();
        node.TryAdd("version", "m:0123456789ab");
        document["pageAssessment"] = node;
        return document;
    }

    [Theory]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang}]}""", PageAssessmentStatus.Assessed, PageCategory.Crime, PageTier.Key, 1)]
    [InlineData("""{"status":"ASSESSED","category":"SCAM_CLAIM","organised":true,"tier":"KEY","parties":[]}""", PageAssessmentStatus.Assessed, PageCategory.ScamClaim, PageTier.Key, 0)]
    [InlineData("""{"status":"ASSESSED","category":"SCAM_CLAIM","organised":false,"tier":"REFERENCE","parties":[{wang}]}""", PageAssessmentStatus.Assessed, PageCategory.ScamClaim, PageTier.Reference, 1)]
    [InlineData("""{"status":"ASSESSED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[]}""", PageAssessmentStatus.Assessed, PageCategory.None, PageTier.NotNegative, 0)]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[]}""", PageAssessmentStatus.Unanswered, null, null, 0)]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{"name":"張文華","kind":"FIRM"}]}""", PageAssessmentStatus.Assessed, PageCategory.Crime, PageTier.Key, 2)]
    public async Task A_page_assessment_the_assessment_can_give_is_taken(string assessment, PageAssessmentStatus status, PageCategory? category, PageTier? tier, int parties)
    {
        var read = (await GetAsync(Assessed(ReadDocuments.Rich(), assessment)))!.PageAssessment!;

        Assert.Equal((status, category, tier, parties), (read.Status, read.Category, read.Tier, read.Parties.Count));
    }

    [Theory]
    [InlineData("""{"organised":false,"parties":[]}""", "$.document.pageAssessment.")]
    [InlineData("""{"status":"ASSESSED","organised":false,"tier":"KEY","parties":[]}""", "pageAssessment.category")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"parties":[]}""", "pageAssessment.tier")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"REFERENCE","parties":[]}""", "pageAssessment.tier")]
    [InlineData("""{"status":"ASSESSED","category":"SCAM_CLAIM","organised":true,"tier":"REFERENCE","parties":[]}""", "pageAssessment.tier")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":true,"tier":"KEY","parties":[]}""", "pageAssessment.organised")]
    [InlineData("""{"status":"ASSESSED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[{wang}]}""", "pageAssessment.parties")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang31}]}""", "pageAssessment.parties")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":" ","kind":"PERSON"}]}""", "pageAssessment.parties[0].name")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{"name":"李四","kind":"PERSON"}]}""", "pageAssessment.parties[1].name")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{wang}]}""", "The platform's document holds no valid value at $.document.pageAssessment.parties[1].")]
    [InlineData("""{"status":"UNANSWERED","category":"CRIME","organised":false,"parties":[]}""", "$.document.pageAssessment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"tier":"KEY","parties":[]}""", "$.document.pageAssessment")]
    [InlineData("""{"status":"UNANSWERED","organised":true,"parties":[]}""", "$.document.pageAssessment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[{wang}]}""", "$.document.pageAssessment")]
    [InlineData("""{"status":"ASSESSED","category":"CRIME","organised":false,"tier":"KEY","parties":[],"version":" "}""", "pageAssessment.version")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":"{long}"}""", "pageAssessment.version")]
    public Task A_page_assessment_the_assessment_cannot_give_refuses_the_answer(string assessment, string at) =>
        RefusedAsync(Assessed(ReadDocuments.Rich(), assessment.Replace("{wang31}", string.Join(",", Enumerable.Repeat(Wang, 31)), StringComparison.Ordinal)
            .Replace("{long}", new string('v', 201), StringComparison.Ordinal)), at);

    [Fact]
    public Task A_page_assessment_on_a_page_not_read_refuses_the_answer() =>
        RefusedAsync(Assessed(NotRead("REFUSED"), """{"status":"UNANSWERED","organised":false,"parties":[]}"""), "The platform's document holds no valid value at $.document.pageAssessment.");
}
