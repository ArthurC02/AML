using System.Net;
using System.Text.Json.Nodes;
using Aml.Services.Cases;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.E2E.Cases;

[EndToEnd(typeof(CaseService))]
public sealed class CaseScenarioTests : IClassFixture<BankAndCloud>
{
    private const string Name = "張文華", Firm = "鼎盛資產管理股份有限公司", Site = "https://news.example.test/";
    private const string FarBirthDate = "2001/2/3", NearBirthDate = "1981/5/20", NoBirthDate = "-";
    private const string OfficialList = "Sanctions Lists\t\n名單資訊:\n機關\t名單\t狀態\t決定日期\t罪名\nSample Ministry of Finance\tSample Sanctions List\t";
    private const string DecidedHit = "HIT DECIDED []｜符合：疑似名單共 1 筆，符合 1 筆。";
    private const string DecidedNoHit = "NO_HIT DECIDED []｜不符合：疑似名單共 1 筆，不符合 1 筆。";
    private const string SamePerson = "7001 MATCH HIT ADVERSE_MEDIA UNKNOWN｜符合：是同一人（證件直接相符）；名單條件：負面新聞成立。";
    private const string LikelyPerson = "7001 PROBABLE_MATCH REVIEW ADVERSE_MEDIA UNKNOWN｜待審核：很可能是同一人（在現有資料的精度內一致）；名單條件：負面新聞成立。";

    private readonly BankAndCloud _world;
    private readonly Outside _outside = new();
    private readonly string _scenario = TestContext.Current.Test!.UniqueID;

    public CaseScenarioTests(BankAndCloud world)
    {
        _world = world;
        _world.Outside = _outside;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Article Indicted(int age) => new($"被告{Name}（{age}歲）涉嫌以假投資詐欺，今天遭臺北地檢署提起公訴。全案編號{_scenario}。", "INDICTED", Name);

    private static string Convicted(int yearOfBirth) =>
        $"臺灣臺北地方法院刑事判決\n115年度金訴字第1號\n被告　{Name}　男　民國{yearOfBirth - 1911}年生\n主文\n{Name}犯加重詐欺取財罪，處有期徒刑二年。\n事實\n{Name}以投資名義向被害人收取款項，經檢察官提起公訴。";

    private static Dictionary<string, string> Screened(params (string Id, string Profile)[] listed)
    {
        var files = Case(Name, "CHANG WEN-HUA", NationalId, [.. listed.Select(l => l.Id)]);
        foreach (var (id, profile) in listed) files[FileName(id)] = profile;
        return files;
    }

    private static (string Id, string Profile) Listed(string id, string dob, string? nationalId = null) => (id, Profile(id, [Name], ["Wen-hua|Chang"], nationalId, dob));

    private static (string Id, string Profile) Reported(string news, (string Id, string Profile) listed) =>
        (listed.Id, $"{listed.Profile}來源:\n編號\t來源\t擷取日期\n1\tSample Daily, 12-Mar-2026, ({Site}{news})\t2026/3/13\n");

    private void HoldsMoreOfTheName()
    {
        _outside.Judgments.Add(Convicted(1980));
        _outside.SearchHits.Add(Site + "found");
        _outside.Articles[Site + "found"] = Indicted(45);
    }

    private async Task<string> SentAsync(string subject, Dictionary<string, string> files, params (string, string)[] fields) =>
        (await _world.Client.PostAsync("/api/v1/cases", ApiCalls.CaseForm(subject, "名單異動", files, fields), Ct).JsonAsync(HttpStatusCode.Accepted)).At("caseId")!;

    private async Task<string[]> OutcomeAsync(string caseId)
    {
        var summary = await _world.Client.FinishedCaseAsync(caseId);
        var alerts = (await _world.Client.GetNodeAsync($"/api/v1/cases/{caseId}")).NodeAt("effective/result/alerts")!.AsArray();
        var workbook = XlsxSheets.Read(await _world.Client.GetByteArrayAsync($"/api/v1/cases/{caseId}/report", Ct));
        var asked = $"{(summary["judgmentLookup"] is null ? "" : "查判決 ")}{(summary["webSearch"] is null ? "" : "搜尋")}";
        return [.. alerts.Select((a, i) => $"{Who(a)} {a.At("identity/decision")} {a.At("pairResult")} {a.At("conditions/0/type")} {a.At("conditions/0/legalStage")}｜{Cell(workbook[i + 1], "P32")}"),
            $"{summary.At("result")} {summary.At("progress/step")} [{asked}]｜{Cell(workbook[^1], "P37")}"];
    }

    private static string Who(JsonNode? alert) => alert.At("profile/profileKey")!.Split(':') is var key && key[0] == "DJ" ? key[1] : key[0];

    private static string Cell((string Name, List<string?[]> Rows) sheet, string question) => sheet.Rows.First(row => row.FirstOrDefault() == question)[2]!;

    [Fact]
    public async Task The_same_national_id_is_the_customer_and_no_further_source_is_asked()
    {
        HoldsMoreOfTheName();

        Assert.Equal([SamePerson, DecidedHit], await OutcomeAsync(await SentAsync("同一人", Screened(Listed("7001", Dob, NationalId)))));
    }

    [Fact]
    public async Task A_namesake_born_two_decades_later_is_somebody_else_and_no_further_source_is_asked()
    {
        HoldsMoreOfTheName();

        Assert.Equal(["7001 NO_MATCH NO_HIT ADVERSE_MEDIA UNKNOWN｜不符合：不是同一人（完整出生日期相差逾兩年）；名單條件：負面新聞成立。", DecidedNoHit],
            await OutcomeAsync(await SentAsync("同名不同人", Screened(Listed("7001", FarBirthDate)))));
    }

    [Fact]
    public async Task Where_the_list_gives_no_birth_date_the_age_in_its_news_shows_somebody_else()
    {
        HoldsMoreOfTheName();
        _outside.Articles[Site + "age"] = Indicted(70);

        Assert.Equal(["7001 NO_MATCH NO_HIT ADVERSE_MEDIA INDICTED｜不符合：不是同一人（所載出生日期或年齡相差逾兩年）；名單條件：負面新聞成立。", DecidedNoHit],
            await OutcomeAsync(await SentAsync("新聞排除", Screened(Reported("age", Listed("7001", NoBirthDate))))));
    }

    [Fact]
    public async Task What_the_list_leaves_open_is_looked_up_then_searched_and_what_is_found_goes_to_the_reviewer()
    {
        HoldsMoreOfTheName();

        Assert.Equal([
            LikelyPerson,
            "WEB REVIEW REVIEW ADVERSE_MEDIA INDICTED｜待審核：無法確定是否為同一人（沒有姓名、國籍、性別以外的佐證、雙方沒有共同直接識別資料）；名單條件：負面新聞成立。",
            "JY REVIEW REVIEW ADVERSE_MEDIA CONVICTED｜待審核：無法確定是否為同一人（僅部分佐證、雙方沒有共同直接識別資料）；名單條件：負面新聞成立。",
            "REVIEW LEFT_TO_REVIEWER [查判決 搜尋]｜待審核：疑似名單共 3 筆，待審核 3 筆。"], await OutcomeAsync(await SentAsync("查完仍待審", Screened(Listed("7001", NearBirthDate)))));
    }

    [Fact]
    public async Task A_judgment_on_a_much_older_namesake_is_set_aside_and_the_listed_person_stays_open()
    {
        _outside.Judgments.Add(Convicted(1956));

        Assert.Equal([
            LikelyPerson,
            "JY NO_MATCH NO_HIT ADVERSE_MEDIA CONVICTED｜不符合：不是同一人（所載出生日期或年齡相差逾兩年）；名單條件：負面新聞成立。",
            "REVIEW LEFT_TO_REVIEWER [查判決 搜尋]｜待審核：疑似名單共 2 筆，待審核 1 筆、不符合 1 筆。"], await OutcomeAsync(await SentAsync("判決是別人", Screened(Listed("7001", NearBirthDate)))));
    }

    [Theory]
    [InlineData("Politically Exposed Person (PEP)\t", "HIT PEP", "符合", "重要政治性職務人士成立", "HIT DECIDED []｜符合：疑似名單共 1 筆，符合 1 筆。")]
    [InlineData(OfficialList + "Active\t2024/5/1\t-", "HIT SANCTION", "符合", "制裁成立", "HIT DECIDED []｜符合：疑似名單共 1 筆，符合 1 筆。")]
    [InlineData(OfficialList + "Delisted\t2024/5/1\t-", "REVIEW SANCTION", "待審核", "制裁無法確定（制裁措施未確認）", "REVIEW LEFT_TO_REVIEWER [查判決 搜尋]｜待審核：疑似名單共 1 筆，待審核 1 筆。")]
    public async Task The_customer_on_a_list_is_a_hit_only_where_the_list_s_own_condition_holds(string category, string result, string label, string condition, string whole)
    {
        var (id, profile) = Listed("7001", Dob, NationalId);

        Assert.Equal([$"7001 MATCH {result} UNKNOWN｜{label}：是同一人（證件直接相符）；名單條件：{condition}。", whole],
            await OutcomeAsync(await SentAsync(condition, Screened((id, profile.Replace("Special Interest Person (SIP)\tFraud", category, StringComparison.Ordinal))))));
    }

    [Fact]
    public async Task A_company_with_the_listed_tax_number_is_the_listed_company()
    {
        var files = Case(Firm, taxId: "53917462", tableRows: ["7001"]);
        files[FileName("7001")] = EntityProfile("7001", Firm, "53917462");

        Assert.Equal(["7001 MATCH HIT ADVERSE_MEDIA UNKNOWN｜符合：是同一實體（實體識別碼直接相符）；名單條件：負面新聞成立。", DecidedHit], await OutcomeAsync(await SentAsync("法人", files)));
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("model-down")]
    public async Task An_article_gone_or_a_language_model_out_of_order_does_not_hold_the_Case(string news)
    {
        _outside.ModelDown = news == "model-down";
        _outside.Articles[Site + "model-down"] = Indicted(45);

        Assert.Equal([SamePerson, DecidedHit], await OutcomeAsync(await SentAsync(news, Screened(Reported(news, Listed("7001", Dob, NationalId))))));
    }

    [Fact]
    public async Task While_the_cloud_is_down_the_Case_says_its_news_is_not_read_and_finishes_by_itself_afterwards()
    {
        _outside.PlatformDown = true;
        _outside.Articles[Site + "late"] = Indicted(45);

        var caseId = await SentAsync("雲端停擺", Screened(Reported("late", Listed("7001", Dob, NationalId))));
        var waiting = await _world.Client.UntilAsync($"/api/v1/cases/{caseId}?view=summary", c => c.At("currentRevision") != "0");
        Assert.Equal(("RUNNING", "READ_NEWS"), (waiting.At("progress/state"), waiting.At("progress/step")));
        _outside.PlatformDown = false;

        Assert.Equal([SamePerson.Replace("UNKNOWN", "INDICTED", StringComparison.Ordinal), DecidedHit], await OutcomeAsync(caseId));
    }

    [Fact]
    public async Task Asked_to_search_the_imported_list_the_system_finds_the_customer_the_bank_named_nobody_for()
    {
        var list = new Dictionary<string, string> { [FileName("8001")] = Profile("8001", [Name], ["Wen-hua|Chang"], NationalId), [FileName("8002")] = Profile("8002", ["王建宏"], ["Chien-hung|Wang"]) };
        await _world.Client.PostAsync("/api/v1/profiles/import", ApiCalls.Form(list), Ct).JsonAsync();

        Assert.Equal([SamePerson.Replace("7001", "8001", StringComparison.Ordinal), DecidedHit], await OutcomeAsync(await SentAsync("自己找名單", Screened(), ("searchList", "true"))));
    }

    [Fact]
    public async Task A_related_party_with_a_common_name_and_nothing_else_to_compare_goes_to_the_reviewer()
    {
        var outcome = await OutcomeAsync(await SentAsync("關聯人", GoldenCaseFiles.Read("GC-12")));

        Assert.Equal(["90000012 REVIEW REVIEW ADVERSE_MEDIA INDICTED", "REVIEW LEFT_TO_REVIEWER [查判決 搜尋]"], outcome.Select(line => line.Split('｜')[0]));
    }

    [Fact]
    public async Task A_usual_Case_answers_each_of_its_candidates_and_the_whole()
    {
        _outside.Articles[Site + "fraud"] = Indicted(45);

        Assert.Equal([
            SamePerson.Replace("UNKNOWN", "INDICTED", StringComparison.Ordinal),
            "7002 NO_MATCH NO_HIT ADVERSE_MEDIA UNKNOWN｜不符合：不是同一人（完整出生日期相差逾兩年）；名單條件：負面新聞成立。",
            "7003 PROBABLE_MATCH REVIEW ADVERSE_MEDIA UNKNOWN｜待審核：很可能是同一人（在現有資料的精度內一致、常見姓名，不直接認定）；名單條件：負面新聞成立。",
            LikelyPerson.Replace("7001", "7004", StringComparison.Ordinal),
            "HIT LEFT_TO_REVIEWER [查判決 搜尋]｜符合：疑似名單共 4 筆，符合 1 筆、待審核 2 筆、不符合 1 筆。"],
            await OutcomeAsync(await SentAsync("一般案件", Screened(Reported("fraud", Listed("7001", Dob, NationalId)), Listed("7002", FarBirthDate), Listed("7003", Dob), Listed("7004", NearBirthDate)))));
    }

    [Fact]
    public async Task A_corrected_list_analysed_again_closes_the_Case_and_keeps_what_was_answered_before()
    {
        var caseId = await SentAsync("名單更正", Screened(Listed("7001", NearBirthDate)));
        Assert.Equal(LikelyPerson, (await OutcomeAsync(caseId))[0]);
        Assert.Equal(caseId, await SentAsync("名單更正", Screened(Listed("7001", NearBirthDate))));

        await _world.Client.PostAsync($"/api/v1/cases/{caseId}/analyses", ApiCalls.Form(Screened(Listed("7001", FarBirthDate))), Ct).JsonAsync(HttpStatusCode.Accepted);

        Assert.StartsWith("7001 NO_MATCH NO_HIT", (await OutcomeAsync(caseId))[0], StringComparison.Ordinal);
        Assert.Equal("PROBABLE_MATCH", (await _world.Client.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/1")).At("result/alerts/0/identity/decision"));
        var told = (await _world.Client.GetNodeAsync("/api/v1/cases/changes?pageSize=100"))["items"]!.AsArray().Last(change => change.At("caseId") == caseId);
        Assert.Equal("NO_HIT", told.At("result"));
    }

    [Fact]
    public async Task An_article_the_bank_attaches_is_read_and_its_namesake_answered_beside_the_list()
    {
        _outside.Articles[Site + "attached"] = Indicted(70);

        Assert.Equal([
            "7001 NO_MATCH NO_HIT ADVERSE_MEDIA UNKNOWN｜不符合：不是同一人（完整出生日期相差逾兩年）；名單條件：負面新聞成立。",
            "WEB NO_MATCH NO_HIT ADVERSE_MEDIA INDICTED｜不符合：不是同一人（所載出生日期或年齡相差逾兩年）；名單條件：負面新聞成立。",
            "NO_HIT DECIDED []｜不符合：疑似名單共 2 筆，不符合 2 筆。"],
            await OutcomeAsync(await SentAsync("附上新聞", Screened(Listed("7001", FarBirthDate)), ("pageUrls", Site + "attached"))));
    }
}
