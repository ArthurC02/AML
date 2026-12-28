using System.Net;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Platform;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseAnalyzer))]
public class PinnedDocumentReadingRequestTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private static readonly DateTimeOffset T0 = new(2026, 12, 5, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly AsOf = new(2026, 12, 5);

    private static PlatformNewsStageReadings Client(PlatformStub platform) =>
        new(new(PlatformStub.Client(platform), Timeout, new ManualTimeProvider(T0)), PlatformStub.KnownCode);

    private static DocumentRecord Pinned(char id, string text, params string[] names) =>
        new(DocumentId.Parse(new string(id, 64)), $"https://news.example.test/a/{id}", DocumentStatus.Read, T0, null, $"https://news.example.test/a/{id}", "text/html", "詐欺案起訴",
            T0, "C0FFEE", text, [.. names.Select((name, i) => new DocumentPerson(ProfileKey.Of($"WEB:{new string(id, 64)}-{i + 1}"), name, [name], [], null, [], [], null, [], null,
                LegalStage.Indicted, StageBasis.Keyword, [], PersonReadBy.RuleRead))], []);

    private static string Named(char id)
    {
        var hash = id switch
        {
            'a' => "69859488323EAD8CCE355CC901A7C19D48EC978CA5C091B146BF9B641097EF82",
            'b' => "38177EC67B54FA7E8844C3F781E48A9016CCB3196B11A1E85CB514D0C23A80AD",
            _ => "57CFB6C7D0846541B21D018ED6E2275F0C3262C1ECAC20A78DCEFD70F97F01AF",
        };
        return $$"""{"documentId":"{{new string(id, 64)}}","textHash":"{{hash}}"}""";
    }

    private static async Task<string> DocumentsBody(IReadOnlyList<DocumentRecord> documents, params string[] names)
    {
        var input = new CaseInput(new ScreenedSubject(SubjectRole.Customer, null, names, null, null, ["TW"], null, null, null, null, [], []),
            [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [], Documents: documents);
        var platform = PlatformStub.Replying(HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<PlatformUnavailableException>(() =>
            Client(platform).ReadAsync(CaseAnalyzer.NewsReadingRequests(input), AsOf, TestContext.Current.CancellationToken).AllAsync());
        return Assert.Single(platform.Sent).Body;
    }

    [Fact]
    public async Task A_pinned_document_s_request_is_the_same_whichever_of_its_persons_the_customer_resembles_or_none()
    {
        DocumentRecord[] document = [Pinned('a', "檢方今日起訴王大明與陳小華。", "王大明", "陳小華")];

        string[] bodies = [await DocumentsBody(document, "王大明"), await DocumentsBody(document, "陳小華"), await DocumentsBody(document, "王大明", "陳小華"), await DocumentsBody(document, "林美玲")];

        Assert.Equal([bodies[0], bodies[0], bodies[0]], bodies[1..]);
        Assert.Equal($$"""{"items":[{"texts":[{{Named('a')}}],"names":["王大明"]},{"texts":[{{Named('a')}}],"names":["陳小華"]}],"asOf":"2026-12-05"}""", bodies[0]);
    }

    [Fact]
    public async Task A_one_person_document_and_a_two_document_Case_are_asked_alike_whether_the_customer_matches_or_not()
    {
        DocumentRecord[] one = [Pinned('b', "張文華遭起訴。", "張文華")];
        DocumentRecord[] two = [Pinned('b', "張文華遭起訴。", "張文華"), Pinned('c', "李志明與陳小華遭起訴。", "李志明", "陳小華")];

        Assert.Equal(await DocumentsBody(one, "張文華"), await DocumentsBody(one, "林美玲"));
        string[] bodies = [await DocumentsBody(two, "張文華"), await DocumentsBody(two, "陳小華"), await DocumentsBody(two, "林美玲")];

        Assert.Equal([bodies[0], bodies[0]], bodies[1..]);
        Assert.Equal($$"""{"items":[{"texts":[{{Named('b')}}],"names":["張文華"]},{"texts":[{{Named('c')}}],"names":["李志明"]},"""
            + $$"""{"texts":[{{Named('c')}}],"names":["陳小華"]}],"asOf":"2026-12-05"}""", bodies[0]);
    }
}
