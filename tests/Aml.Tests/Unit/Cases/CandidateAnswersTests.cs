using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.Report;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.Search;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Tests.Unit.Cases.ReviewedCase;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class CandidateAnswersTests
{
    private const string Undecided = "無法確定是否為同一人（沒有姓名、國籍、性別以外的佐證、雙方沒有共同直接識別資料）";

    private static CandidatePage Page(CaseInput input, Func<CaseAnalysis, CaseAnalysis>? after = null) => Assert.Single(Report(input, after).Candidates);

    private static NewsItem News(string text) => new("DOC1", "詐欺案起訴", "某報", new PartialDate(2026, 3, 1), text);

    [Fact]
    public void The_nine_fields_are_the_workbooks_items_and_say_what_the_list_does_not_hold()
    {
        var page = Page(Input(Customer(Passport), Listed(1, new PartialDate(1970, 3, 5)) with { Identifications = [Passport] }));

        Assert.Equal([("P01", "中文姓名", "張文華"), ("P02", "英文姓名（含拼音／順序）", "名單未記載"), ("P03", "國籍／所在地國家", "台灣"), ("P04", "年齡", "1970-03-05（56 歲）"), ("P05", "性別", "男"),
            ("P06", "證件號碼／統編", "護照 P12****78"), ("P07", "地址", "名單未記載"), ("P08", "職業或任職機構", "名單未記載"), ("P09", "其他可識別身分資訊", "名單未記載")],
            page.Blocks[0].Answers.Select(answer => (answer.Number, answer.Item, answer.Answer)));
        Assert.Equal([("A｜疑似名單基本資訊 P01–P09", "1A"), ("D｜欄位比對 P23–P31", "2"), ("E｜名單判斷 P32–P36", "3")],
            page.Blocks.Where(block => block.ScoreGroup is "1A" or "2" or "3").Select(block => (block.Title, block.ScoreGroup)));
        Assert.All(page.Blocks.Where(block => block.ScoreGroup is "1A" or "2" or "3").SelectMany(block => block.Answers), answer => Assert.False(string.IsNullOrWhiteSpace(answer.Answer)));
    }

    [Fact]
    public void A_document_match_is_said_with_its_evidence_and_the_human_s_part()
    {
        var page = Page(Input(Customer(Passport), Listed(1) with { Identifications = [Passport] }));

        Assert.Equal("符合：是同一人（證件直接相符）；名單條件：負面新聞成立。", page.Said("P32"));
        Assert.Equal("本行客戶資料：中文姓名、國籍／所在地國家、年齡、性別、證件號碼／統編；名單記錄 DJ:1（Special Interest Person (SIP) / Fraud）：中文姓名、國籍／所在地國家、性別、證件號碼／統編。", page.Said("P33"));
        Assert.Equal("未使用外部資料：沒有附加新聞，也沒有讀取網頁、查詢裁判書或搜尋網頁。", page.Said("P34"));
        Assert.Equal("一致 4 項：中文姓名、國籍／所在地國家、性別、證件號碼／統編；無法比對 5 項：英文姓名、年齡、地址、職業或任職機構、其他可識別身分資訊。"
            + "支持是同一人的佐證：證件（強度唯一）；佐證足以認定是同一對象。", page.Said("P35"));
        Assert.Equal("決定依據：證件一致，判斷是同一人。名單條件：負面新聞成立，結論為「符合」。據以判斷的資料經查證有誤時，身分判斷才會改變。"
            + "第 22 條建議：列為名單對象（第 22 條：身分相符且條件成立），僅供參考。待查核（尚未執行）：地區關聯、判決當事人身分。", page.Said("P36"));
    }

    [Fact]
    public void A_hard_conflict_is_said_as_the_reason_it_is_not_the_person()
    {
        var page = Page(Input(Customer(), Listed(1, new PartialDate(1970, 3, 5))));

        Assert.Equal("不符合：不是同一人（完整出生日期相差逾兩年）；名單條件：負面新聞成立。", page.Said("P32"));
        Assert.Equal("一致 3 項：中文姓名、國籍／所在地國家、性別；不一致 1 項：年齡；無法比對 5 項：英文姓名、證件號碼／統編、地址、職業或任職機構、其他可識別身分資訊。"
            + "沒有支持是同一人的佐證（姓名、國籍、性別相符只是前提條件，不算佐證）；指向不是同一人的證據：出生日期；不利的證據足以排除同一對象。", page.Said("P35"));
        Assert.Equal("決定依據：出生日期不一致（完整出生日期相差逾兩年），判斷不是同一人。名單條件：負面新聞成立，結論為「不符合」。據以判斷的資料經查證有誤時，身分判斷才會改變。"
            + "第 22 條建議：不列為名單對象（第 22 條：身分不符），僅供參考。", page.Said("P36"));
    }

    [Fact]
    public void A_death_before_the_customer_s_birth_is_said_as_the_evidence_against()
    {
        var report = Report(Input(Customer(), Listed(1) with { DateOfDeath = new PartialDate(1955, 5, 1) }));

        Assert.EndsWith("；指向不是同一人的證據：名單人物死於受檢對象出生前；不利的證據足以排除同一對象。", report.Candidates[0].Said("P35"), StringComparison.Ordinal);
        Assert.Equal("有指向不是同一人的證據：疑似名單 1（名單人物死於受檢對象出生前）。", report.Overall.Said("P40"));
    }

    [Fact]
    public void A_recorded_death_and_an_inactive_record_are_shown_with_the_list_data()
    {
        string? ListData(SourceProfile listed) => Page(Input(Customer(), listed)).Said("P33")!.Split("、性別")[^1];

        Assert.Equal("。", ListData(Listed(1) with { Deceased = false, RecordStatus = "Active" }));
        Assert.Equal("；名單記載此人已於 2010-01 死亡，請核對客戶是否在世及所附新聞的日期。", ListData(Listed(1) with { DateOfDeath = new PartialDate(2010, 1) }));
        Assert.Equal("；名單記載此人已於 2010-01 或 2012 死亡，請核對客戶是否在世及所附新聞的日期。", ListData(Listed(1) with { DeathDateCandidates = [new PartialDate(2010, 1), new PartialDate(2012)] }));
        Assert.Equal("；名單記載此人已故（未載死亡日期），請核對客戶是否在世；名單記錄的狀態為「Inactive」，請向名單供應商確認是否仍有效。", ListData(Listed(1) with { Deceased = true, RecordStatus = "Inactive" }));
    }

    [Fact]
    public void What_the_news_states_against_the_person_is_evidence_against_in_the_whole_Case() => Assert.Equal(
        "有指向不是同一人的證據：疑似名單 1（新聞所載性別不符）。", Report(ScreenedPair.Input(Customer(), Listed(1), News("張文華（女）涉嫌詐欺，遭檢方起訴。"))).Overall.Said("P40"));

    [Fact]
    public void A_review_without_a_leaning_says_its_gap_and_what_would_change_it()
    {
        var page = Page(Input(Customer(), Listed(1)));

        Assert.Equal($"待審核：{Undecided}；名單條件：負面新聞成立。", page.Said("P32"));
        Assert.Equal($"{Undecided}。名單條件：負面新聞成立，結論為「待審核」。取得下列資料會改變身分判斷：若同類證件相符，是同一人；若完整出生日期相符，很可能是同一人；若完整出生日期相差逾 2 年，不是同一人。"
            + "第 22 條無法給建議（2026-10-14 函釋可能適用、第 22 條③：無法判定）。待查核（尚未執行）：地區關聯、判決當事人身分。", page.Said("P36"));
    }

    [Theory]
    [InlineData("row 2", "符合（待審核）：很可能是同一人（唯一識別碼相符）；名單條件：負面新聞成立。")]
    [InlineData("row 3", "符合（待審核）：很可能是同一人（完整出生日期相符，另有其他佐證）；名單條件：負面新聞成立。")]
    [InlineData("row 4", "待審核：很可能是同一人（在現有資料的精度內一致、雙方沒有共同直接識別資料）；名單條件：負面新聞成立。")]
    [InlineData("entity, names differ", "符合（待審核）：很可能是同一實體（實體識別碼相符）；名單條件：負面新聞成立。")]
    public void A_review_shows_its_leaning(string pair, string said)
    {
        var (subject, profile) = LeaningPair.Pair(pair);
        Assert.Equal(said, Page(ScreenedPair.Input(subject, profile)).Said("P32"));
    }

    [Fact]
    public void A_review_that_leans_away_says_what_the_news_states_and_that_the_list_does_not()
    {
        var page = Page(ScreenedPair.Input(Customer(), Listed(1) with { Gender = null }, News("張文華（女）涉嫌詐欺，遭檢方起訴。")));

        Assert.Equal("名單未記載；來源文件所載：性別 女", page.Said("P05"));
        Assert.Equal("不一致：名單未記載性別（新聞所載性別不符）；新聞所載性別 女", page.Said("P27"));
        Assert.Equal("不符合（待審核）：無法確定是否為同一人（沒有姓名、國籍、性別以外的佐證、新聞所載性別不符、雙方沒有共同直接識別資料、有不利事實而沒有任何佐證）；名單條件：負面新聞成立。", page.Said("P32"));
        Assert.Equal("附加新聞 1 筆（某報：詐欺案起訴）。", page.Said("P34"));
        Assert.Contains("不一致 1 項：性別；無法比對 6 項：英文姓名、年齡、證件號碼／統編、地址、職業或任職機構、其他可識別身分資訊。", page.Said("P35"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_condition_that_does_not_hold_is_no_match_whoever_it_is()
    {
        var input = Input(Customer(), Listed(1) with { Categories = [new SourceCategory("Politically Exposed Person", "Minister")] });
        var page = Page(input with { Rows = [input.Rows[0] with { Flags = ScreenedPair.Flags(pep: FlagValue.No) }] });

        Assert.StartsWith("不符合：不論是否為同一人，名單條件都不成立；名單條件：重要政治性職務人士不成立", page.Said("P32"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_birth_date_only_in_the_notes_is_said_as_the_notes()
    {
        var (subject, profile) = LeaningPair.Pair("row 2, notes state a far birth date");
        var page = Page(ScreenedPair.Input(subject, profile));

        Assert.StartsWith("名單欄位未記載；名單附註（名單資料_1.txt:1 Profile 第 1 句）記載名單人物出生日期 1950，", page.Said("P04"), StringComparison.Ordinal);
        Assert.EndsWith("證件號碼／統編、名單附註。", page.Said("P33"), StringComparison.Ordinal);
        Assert.Contains("現有規則不足以認定或排除，須由人員覆核上述證據。", page.Said("P36"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_related_party_is_not_called_the_customer() =>
        Assert.Equal("張文華，與本行關聯人資料一致", Page(Input(Customer() with { Role = Core.PartiesAndLists.Parties.SubjectRole.RelatedParty, Relationship = "配偶" }, Listed(1))).Said("P23"));

    [Fact]
    public void A_person_on_a_received_page_is_not_a_list_record()
    {
        var page = Page(NamedOnDocument.Input(NamedOnDocument.Document("臺北地檢署偵結詐欺案，被告王大明（男，46歲）遭提起公訴。")));

        Assert.Equal(("名單未記載；來源文件所載：年齡 46歲", "名單未記載；來源文件所載：性別 男"), (page.Said("P04"), page.Said("P05")));
        Assert.Equal("本行客戶資料：中文姓名、國籍／所在地國家、年齡、性別；此對象取自網頁，沒有本行名單記錄。", page.Said("P33"));
        Assert.Equal("網頁 1 筆（news.example.test：詐欺案起訴）；已比對 1 份網頁或裁判書所載的人物或公司。", page.Said("P34"));
    }

    [Fact]
    public void A_person_in_a_judgment_is_said_to_come_from_the_court()
    {
        const string name = "司徒明德";
        var read = DocumentLookups.Judgment($"被告{name}犯詐欺取財罪，處有期徒刑一年。");
        var judgment = read with { Persons = [.. read.Persons!.Select((p, i) => p with { ProfileKey = ProfileKey.DocumentPerson(read.DocumentId, i + 1, read.JudgmentId) })] };
        var page = Page(NamedOnDocument.Input(judgment, NamedOnDocument.Subject(name)));

        Assert.StartsWith("JY:", page.Identification, StringComparison.Ordinal);
        Assert.EndsWith("；此對象取自法院裁判書，沒有本行名單記錄。", page.Said("P33"), StringComparison.Ordinal);
        Assert.StartsWith("法院裁判書 1 筆（", page.Said("P34"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_firm_on_a_page_is_an_entity_compared_by_name_alone()
    {
        var page = Page(NamedOnDocument.Input(FirmOnDocument.Document(FirmOnDocument.Assessed(PageTier.Key, FirmOnDocument.Parties)), FirmOnDocument.Company()));

        Assert.Equal("不適用：名單對象不是自然人", page.Said("P04"));
        Assert.Equal("部分一致（公司名稱主體相同）：客戶 鼎盛資產管理股份有限公司；名單 鼎盛資產管理公司、鼎盛資產管理股份有限公司高雄分公司", page.Said("P23"));
        Assert.Equal("無法比對：名單未記載國籍／所在地國家；來源文件只列公司名稱，沒有此欄位，文件所列公司不讀取此欄位", page.Said("P25"));
        Assert.Equal("待審核：無法確定是否為同一實體（法人與組織名稱相符）；名單條件：負面新聞無法確定（未讀出此公司在案件中的法律階段）。", page.Said("P32"));
    }

    [Fact]
    public void The_outside_material_says_what_was_used_and_what_was_not_read()
    {
        var read = DocumentId.Of("https://news.example.test/1");
        RequestedDocument[] pages = [new(read, DocumentStatus.Read, DocumentOutcome.Pinned), new(DocumentId.Of("https://news.example.test/2"), DocumentStatus.Refused, DocumentOutcome.DocumentNotRead)];
        var input = ScreenedPair.Input(Customer(), Listed(1), News("張文華涉嫌詐欺。"), News("張文華遭起訴。") with { ItemId = read.ToString(), Publisher = "news.example.test", Title = "起訴" });
        string? Outside(Func<CaseAnalysis, CaseAnalysis> after) => Page(input, after).Said("P34");

        Assert.Equal("附加新聞 1 筆（某報：詐欺案起訴）；依網址讀取的新聞網頁 1 筆（news.example.test：起訴）；案件網址 2 頁中有 1 頁未讀入；"
            + "裁判書查詢不完整，不得視為查無裁判書（裁判書尚未收集）；網頁搜尋不完整，不得視為查無相關網頁（保留的網頁中有 2 頁未讀取）。",
            Outside(a => a with { RequestedDocuments = pages, JudgmentLookup = JudgmentLookup.Of(new("l-1"), null, [LookupIncompleteness.JudgmentsNotCollected]), LatestSearch = new(new SearchId("s-1"), 2) }));
        Assert.Equal("沒有附加新聞，已讀入的網頁中也沒有疑似名單的新聞；案件網址 1 頁都已讀入；已搜尋網頁，保留的網頁都已讀取。",
            Page(Input(Customer(), Listed(1)), a => a with { RequestedDocuments = [pages[0]], LatestSearch = new(new SearchId("s-1"), 0) }).Said("P34"));
    }
}
