using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.PublicTextReading.Platform;
using static Aml.Tests.PlatformDocumentWire;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PlatformDocuments), typeof(PageJudgment))]
public class PlatformPageJudgmentTests
{
    private const string Wang = """{"name":"張文華","kind":"PERSON"}""";

    private static JsonObject Judged(JsonObject document, string judgment)
    {
        var node = JsonNode.Parse(judgment.Replace("{wang}", Wang, StringComparison.Ordinal))!.AsObject();
        node.TryAdd("version", "m:0123456789ab");
        document["pageJudgment"] = node;
        return document;
    }

    [Theory]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang}]}""", PageJudgmentStatus.Judged, PageCategory.Crime, PageTier.Key, 1)]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":true,"tier":"KEY","parties":[]}""", PageJudgmentStatus.Judged, PageCategory.ScamClaim, PageTier.Key, 0)]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":false,"tier":"REFERENCE","parties":[{wang}]}""", PageJudgmentStatus.Judged, PageCategory.ScamClaim, PageTier.Reference, 1)]
    [InlineData("""{"status":"JUDGED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[]}""", PageJudgmentStatus.Judged, PageCategory.None, PageTier.NotNegative, 0)]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[]}""", PageJudgmentStatus.Unanswered, null, null, 0)]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{"name":"張文華","kind":"FIRM"}]}""", PageJudgmentStatus.Judged, PageCategory.Crime, PageTier.Key, 2)]
    public async Task A_page_judgment_the_judgment_can_give_is_taken(string judgment, PageJudgmentStatus status, PageCategory? category, PageTier? tier, int parties)
    {
        var read = (await GetAsync(Judged(ReadDocuments.Rich(), judgment)))!.PageJudgment!;

        Assert.Equal((status, category, tier, parties), (read.Status, read.Category, read.Tier, read.Parties.Count));
    }

    [Theory]
    [InlineData("""{"organised":false,"parties":[]}""", "$.document.pageJudgment.")]
    [InlineData("""{"status":"JUDGED","organised":false,"tier":"KEY","parties":[]}""", "pageJudgment.category")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"parties":[]}""", "pageJudgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"REFERENCE","parties":[]}""", "pageJudgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"SCAM_CLAIM","organised":true,"tier":"REFERENCE","parties":[]}""", "pageJudgment.tier")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":true,"tier":"KEY","parties":[]}""", "pageJudgment.organised")]
    [InlineData("""{"status":"JUDGED","category":"NONE","organised":false,"tier":"NOT_NEGATIVE","parties":[{wang}]}""", "pageJudgment.parties")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang31}]}""", "pageJudgment.parties")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{"name":" ","kind":"PERSON"}]}""", "pageJudgment.parties[0].name")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{"name":"李四","kind":"PERSON"}]}""", "pageJudgment.parties[1].name")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[{wang},{wang}]}""", "The platform's document holds no valid value at $.document.pageJudgment.parties[1].")]
    [InlineData("""{"status":"UNANSWERED","category":"CRIME","organised":false,"parties":[]}""", "$.document.pageJudgment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"tier":"KEY","parties":[]}""", "$.document.pageJudgment")]
    [InlineData("""{"status":"UNANSWERED","organised":true,"parties":[]}""", "$.document.pageJudgment")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[{wang}]}""", "$.document.pageJudgment")]
    [InlineData("""{"status":"JUDGED","category":"CRIME","organised":false,"tier":"KEY","parties":[],"version":" "}""", "pageJudgment.version")]
    [InlineData("""{"status":"UNANSWERED","organised":false,"parties":[],"version":"{long}"}""", "pageJudgment.version")]
    public Task A_page_judgment_the_judgment_cannot_give_refuses_the_answer(string judgment, string at) =>
        RefusedAsync(Judged(ReadDocuments.Rich(), judgment.Replace("{wang31}", string.Join(",", Enumerable.Repeat(Wang, 31)), StringComparison.Ordinal)
            .Replace("{long}", new string('v', 201), StringComparison.Ordinal)), at);

    [Fact]
    public Task A_page_judgment_on_a_page_not_read_refuses_the_answer() =>
        RefusedAsync(Judged(NotRead("REFUSED"), """{"status":"UNANSWERED","organised":false,"parties":[]}"""), "The platform's document holds no valid value at $.document.pageJudgment.");
}
