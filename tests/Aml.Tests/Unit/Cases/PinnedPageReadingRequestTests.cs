using System.Net;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// What a Case asks readText for its pinned pages (platform-contract.md, system-overview.md#personal-data-boundary), as
/// the bank side's client sends it. The client itself: Unit/PublicTextReading/PlatformNewsStageReadingsTests.
/// </summary>
[Unit(typeof(CaseAnalyzer))]
public class PinnedPageReadingRequestTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    private static PlatformNewsStageReadings Client(PlatformStub platform, TimeProvider? clock = null, Action<int, int?, TimeSpan>? observe = null) =>
        new(PlatformStub.Client(platform), Timeout, clock ?? new ManualTimeProvider(T0), PlatformStub.KnownCode, observe);

    private static PageRecord Pinned(char id, string text, params string[] names) =>
        new(PageId.Parse(new string(id, 64)), $"https://news.example.test/a/{id}", PageStatus.Read, T0, null, $"https://news.example.test/a/{id}", "text/html", "詐欺案起訴",
            T0, "C0FFEE", text, [.. names.Select((name, i) => new PagePerson(ProfileKey.Of($"WEB:{new string(id, 64)}-{i + 1}"), name, [name], [], null, [], [], null, [], null,
                LegalStage.Indicted, StageBasis.Keyword, null, [], [], PersonReadBy.RuleRead))], []);

    // The body readText receives for a Case whose subject is written as names, with these pinned pages and nothing else.
    private static async Task<string> PagesBody(IReadOnlyList<PageRecord> pages, params string[] names)
    {
        var input = new CaseInput(new ScreenedSubject(SubjectRole.Customer, null, names, null, null, ["TW"], null, null, null, null, [], []),
            [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Pages: pages);
        var platform = PlatformStub.Replying(HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(platform).ReadAsync(CaseAnalyzer.NewsReadingRequests(input), AsOf, TestContext.Current.CancellationToken));
        return Assert.Single(platform.Sent).Body;
    }

    // Pinned pages (system-overview.md#personal-data-boundary): whom the customer resembles, on which page, or whether anyone,
    // decides nothing that is sent. Every pinned page is asked, every person of it alike, with the page's text and their own
    // names, in the Case's page order and each page's person order.
    [Fact]
    public async Task A_pinned_page_s_request_is_the_same_whichever_of_its_persons_the_customer_resembles_or_none()
    {
        PageRecord[] page = [Pinned('a', "檢方今日起訴王大明與陳小華。", "王大明", "陳小華")];

        string[] bodies = [await PagesBody(page, "王大明"), await PagesBody(page, "陳小華"), await PagesBody(page, "王大明", "陳小華"), await PagesBody(page, "林美玲")];

        Assert.Equal([bodies[0], bodies[0], bodies[0]], bodies[1..]);
        Assert.Equal("""{"items":[{"texts":["檢方今日起訴王大明與陳小華。"],"names":["王大明"],"digestOnly":true},{"texts":["檢方今日起訴王大明與陳小華。"],"names":["陳小華"],"digestOnly":true}],"asOf":"2026-12-05"}""",
            bodies[0]);
    }

    [Fact]
    public async Task A_one_person_page_and_a_two_page_Case_are_asked_alike_whether_the_customer_matches_or_not()
    {
        PageRecord[] one = [Pinned('b', "張文華遭起訴。", "張文華")];
        PageRecord[] two = [Pinned('b', "張文華遭起訴。", "張文華"), Pinned('c', "李志明與陳小華遭起訴。", "李志明", "陳小華")];

        Assert.Equal(await PagesBody(one, "張文華"), await PagesBody(one, "林美玲"));
        string[] bodies = [await PagesBody(two, "張文華"), await PagesBody(two, "陳小華"), await PagesBody(two, "林美玲")];

        Assert.Equal([bodies[0], bodies[0]], bodies[1..]);
        Assert.Equal("""{"items":[{"texts":["張文華遭起訴。"],"names":["張文華"],"digestOnly":true},{"texts":["李志明與陳小華遭起訴。"],"names":["李志明"],"digestOnly":true},"""
            + """{"texts":["李志明與陳小華遭起訴。"],"names":["陳小華"],"digestOnly":true}],"asOf":"2026-12-05"}""", bodies[0]);
    }
}
