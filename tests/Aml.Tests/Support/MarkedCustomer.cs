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

    public static object Case(bool relatedParty = false, string[]? documentIds = null, string[]? pageUrls = null) =>
        new { subjectRef = SubjectRef, triggerEventId = TriggerId, files = Files(relatedParty), documentIds, pageUrls };

    public static Dictionary<string, string> Files(bool relatedParty = false) => new()
    {
        ["客戶-背景資料.txt"] = $"基本資料\n客戶號碼\n{CustomerNumber}\n性別\n男\n稅號/統一編號\n-\n客戶名稱\n{EnglishName}\n出生日期\n1971/3/14\n證件種類\n身分證統一編號\n"
            + $"國籍 1\nTaiwan\n發照地\n-\n本地名稱\n{Name}\n證件號碼\n{NationalId}\n國籍 2\n-\n詳細資料\n客戶類型\n個人\n職業\n服務業(7)\n",
        ["客戶-聯絡資料.txt"] = $"永久地址(國家)\n地址\n{Address}\n國家\nTaiwan\n",
        ["客戶-關聯人背景資料.txt"] = $"參考號碼 ：\n{RelativeRef}\n姓名/名稱 ：\n{RelativeName}\n性別 ：\n女\n出生日期 ：\n1965/7/9\n國籍 ：\nTaiwan\n證件種類 ：\n身分證統一編號\n證件號碼 ：\n{RelativeId}\n類型 ：\n個人\n",
        ["案件資訊.txt"] = "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
            + (relatedParty ? $"1\t{RelativeName}\t配偶\t{RelativeRef}\t姓名/名稱\t-\n" : $"1\t{Name}\t客戶\t-\t客戶名稱\t-\n")
            + "\n疑似符合的名單資料\n編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
            + $"1\t{ListName}\t100\tDJ PRIMARY\t{ProfileId}\t-\t-\t-\t不是\t\t\t\n",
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
    private readonly ConcurrentQueue<SentRequest> _sent = new();

    public IReadOnlyList<SentRequest> All => [.. _sent];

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
