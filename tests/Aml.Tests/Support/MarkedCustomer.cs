using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aml.Tests;

internal static class MarkedCustomer
{
    public const string Name = "司徒標記", EnglishName = "MARKERENGLISHNAME", SubjectRef = "subj-marker-31337", TriggerId = "evt-marker-31337", ProfileId = "7100001";

    private const string CustomerNumber = "C7654321", NationalId = "Q298765432", Address = "標記市標記路九十九號", RelativeName = "歐陽記號", RelativeId = "R276543219", RelativeRef = "R7777777",
        ListName = "張文華";

    public static string[] Markers(string caseId) =>
    [
        Name, EnglishName, CustomerNumber, NationalId, Address, RelativeName, RelativeId, RelativeRef, SubjectRef, TriggerId, caseId,
        "1971/3/14", "1971-03-14", "19710314", "1971年3月14日", "1965/7/9", "1965-07-09", "19650709",
    ];

    public static object Case(bool relatedParty = false, string[]? pageUrls = null) => new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty), pageUrls };

    public static Dictionary<string, string> Files(bool relatedParty = false) => new()
    {
        ["客戶-背景資料.txt"] = $"基本資料\n客戶號碼\n{CustomerNumber}\n性別\n男\n稅號/統一編號\n-\n客戶名稱\n{EnglishName}\n出生日期\n1971/3/14\n證件種類\n身分證統一編號\n"
            + $"國籍 1\nTaiwan\n發照地\n-\n本地名稱\n{Name}\n證件號碼\n{NationalId}\n國籍 2\n-\n詳細資料\n客戶類型\n個人\n職業\n服務業(7)\n",
        ["客戶-聯絡資料.txt"] = $"永久地址(國家)\n地址\n{Address}\n國家\nTaiwan\n",
        ["客戶-關聯人背景資料.txt"] = $"參考號碼 ：\n{RelativeRef}\n姓名/名稱 ：\n{RelativeName}\n性別 ：\n女\n出生日期 ：\n1965/7/9\n國籍 ：\nTaiwan\n證件種類 ：\n身分證統一編號\n證件號碼 ：\n{RelativeId}\n類型 ：\n個人\n",
        ["案件資訊.txt"] = CaseTable.Of(relatedParty ? CaseTable.RelatedParty(RelativeName, RelativeRef) : CaseTable.Customer(Name), CaseTable.Candidate(ListName, ProfileId)),
        [ListSearchFiles.FileName(ProfileId)] = ListSearchFiles.Profile(ProfileId, [ListName], ["Wen-hua|Chang"]),
        [$"新聞資訊_{ProfileId}.txt"] = $"檢方今日起訴{ListName}，指其涉嫌詐欺。",
    };
}

internal sealed record SentRequest(string Method, string Url, IReadOnlyList<string> Headers, string Body)
{
    public string Operation => $"{Method} {Url}";

    public JsonNode Json => JsonNode.Parse(Body)!;

    public bool HeadNames(string marker) => $"{Url}\n{string.Join('\n', Headers)}".Contains(marker, StringComparison.OrdinalIgnoreCase);

    public bool BodyNames(string marker) => $"{Body}\n{Uri.UnescapeDataString(Body)}".Contains(marker, StringComparison.OrdinalIgnoreCase);

    public IEnumerable<string> Paths => Body.Length == 0 ? [] : Walk(Json, "").Select(p => p.Path);

    public IEnumerable<string> Texts => Body.Length == 0 ? [] : Walk(Json, "").Where(p => p.Value?.GetValueKind() == JsonValueKind.String).Select(p => p.Value!.GetValue<string>());

    private static IEnumerable<(string Path, JsonNode? Value)> Walk(JsonNode? node, string path) => node switch
    {
        JsonObject o => o.SelectMany(p => Below(path.Length == 0 ? p.Key : $"{path}.{p.Key}", p.Value)),
        JsonArray a => a.SelectMany(i => Below(path + "[]", i)),
        _ => [],
    };

    private static IEnumerable<(string Path, JsonNode? Value)> Below(string path, JsonNode? value) => [(path, value), .. Walk(value, path)];
}

internal sealed class SentRequests
{
    public static readonly string[] JsonHeaders = ["Accept: application/json", "Content-Type: application/json; charset=utf-8"];

    private readonly ConcurrentQueue<SentRequest> _sent = new();

    public IReadOnlyList<SentRequest> All => [.. _sent];

    public void AssertNamesOnlyIn(string caseId, EveryLog log, Func<string, IEnumerable<SentRequest>> bodies)
    {
        Assert.NotEmpty(log.Entries);
        Assert.All(MarkedCustomer.Markers(caseId), marker =>
        {
            Assert.DoesNotContain(All, s => s.HeadNames(marker));
            Assert.DoesNotContain(All.Except(bodies(marker)), s => s.BodyNames(marker));
            Assert.DoesNotContain(log.Entries, l => l.Contains(marker, StringComparison.OrdinalIgnoreCase));
        });
    }

    public DelegatingHandler Handler() => new Recording(_sent);

    private sealed class Recording(ConcurrentQueue<SentRequest> sent) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
                .Select(h => Uri.UnescapeDataString($"{h.Key}: {string.Join(",", h.Value)}")).ToList();
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            sent.Enqueue(new(request.Method.Method, Uri.UnescapeDataString(request.RequestUri!.AbsoluteUri), headers, body));
            return await base.SendAsync(request, cancellationToken);
        }
    }
}
