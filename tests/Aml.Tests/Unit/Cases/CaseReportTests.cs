using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.Cases.Report;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.Search;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The Case report as its tables, before any format (pipeline-api-and-batch.md#case-report): the twelve documented tables in
/// order, stamped with the revision's time, and the columns the full view adds to the summary view.
/// </summary>
[Unit(typeof(CaseReport))]
public class CaseReportTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private static CaseReport Report(ReportView view) => CaseReport.Of(
        new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0),
        new AnalysisRecord(new CaseId("c1"), 1, ScreeningAssessment.NoHit, new CaseAnalysis([], [], []), null, null, null, T0.AddMinutes(5)),
        view);

    // 張文華, born 1981-03-05, against a list record Chang Wen-hua born 1970-03-05 unless another date is given: no address on either side.
    private static AnalysisRecord PairRevision(PartialDate? profileBorn = null, string? newsText = null)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1981, 3, 5), ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["Chang Wen-hua"], [profileBorn ?? new PartialDate(1970, 3, 5)], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        var news = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>();
        if (newsText is not null) news[new("1")] = [new NewsItem(new("1"), null, "詐欺案起訴", "news.example.test", new PartialDate(2026, 11, 1), newsText)];
        var input = new CaseInput(s, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, news, []);
        var analysis = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 3));
        return new AnalysisRecord(new CaseId("c1"), 1, ScreeningAssessment.Review, analysis, ExplanationBuilder.Build(input, analysis), null, null, T0);
    }

    [Theory]
    [InlineData(ReportView.Summary)]
    [InlineData(ReportView.Full)]
    public void The_report_is_the_twelve_documented_tables_in_order_stamped_with_the_revision_time(ReportView view)
    {
        var report = Report(view);

        Assert.Equal(["說明", "命中", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", "模型人物", "模型事件", "變更", "代碼"], report.Tables.Select(t => t.Name));
        Assert.Equal(["類別", "項目", "值"], report.Tables[0].Columns.Select(c => c.Header));
        Assert.Equal(T0.AddMinutes(5), report.Stamp);
    }

    // The columns view=full adds, by table, as the case report section lists them; every other table is the same in both views.
    [Theory]
    [InlineData("說明")]
    [InlineData("命中", "受檢對象", "命中的姓名", "摘要：內部資料", "摘要：外部資料", "摘要：相符與差異", "摘要：關鍵佐證或缺口", "摘要：結論", "新聞摘要")]
    [InlineData("比對", "受檢對象的值", "名單的值", "備註")]
    [InlineData("證據", "說明")]
    [InlineData("證據分數")]
    [InlineData("來源", "名稱", "網址")]
    [InlineData("新聞人物", "姓名", "識別資訊")]
    [InlineData("新聞事件", "當事人", "原文")]
    [InlineData("模型人物", "名稱", "其他寫法")]
    [InlineData("模型事件", "名稱", "原文")]
    [InlineData("變更")]
    [InlineData("代碼")]
    public void The_full_view_adds_the_identifying_columns_and_the_summary_view_holds_none(string table, params string[] added)
    {
        var summary = Report(ReportView.Summary).Tables.Single(t => t.Name == table).Columns;
        var full = Report(ReportView.Full).Tables.Single(t => t.Name == table).Columns;

        Assert.DoesNotContain(summary, c => c.Identifying);
        Assert.Equal(added, full.Where(c => c.Identifying).Select(c => c.Header));
        Assert.Equal(full.Where(c => !c.Identifying).Select(c => c.Header), summary.Select(c => c.Header));
    }

    // The summary view's hits table: no summary sentence, since they quote compared values and notes (case report section).
    [Fact]
    public void The_summary_views_hits_table_holds_the_documented_columns() =>
        Assert.Equal(
            ["命中編號", "名單編號", "名單鍵", "名單名稱", "名單類別", "RCA", "附新聞", "名單條件", "身分判斷", "第三階段列號", "硬衝突", "身分理由碼", "結果", "結果代碼",
             "複核優先序", "對外理由碼", "第 22 條建議", "第 22 條理由碼", "待查核事項", "資料品質", "無法比對項目", "若條件改變", "證據分數：身分合計", "證據分數：註記"],
            Report(ReportView.Summary).Tables.Single(t => t.Name == "命中").Columns.Select(c => c.Header));

    // The 比對 table: a status as word（CODE）, the code in 代碼; a missing compared value reads 無資料 (the explanation keeps null).
    [Fact]
    public void The_comparison_table_words_its_statuses_and_says_when_a_value_is_missing()
    {
        var revision = PairRevision();
        var table = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0), revision, ReportView.Full).Tables;
        var rows = table.Single(t => t.Name == "比對").Rows.ToDictionary(r => (string)r[1]!, r => (Subject: r[2], Profile: r[3], Status: r[4]));

        Assert.Equal(("張文華", "無資料"), (rows["中文姓名"].Subject, rows["中文姓名"].Profile));
        Assert.Equal(("無資料", "Chang Wen-hua"), (rows["英文姓名"].Subject, rows["英文姓名"].Profile));
        Assert.Equal(("無資料", "無資料"), (rows["地址"].Subject, rows["地址"].Profile));
        Assert.Equal("一致（EXACT）", rows["國籍／所在地國家"].Status);
        // Years exactly 11 apart with the same month and day: the calendar pattern, uncertain (identity-rules.md#the-calendar-pattern).
        Assert.Equal("無法判定（UNCERTAIN）", rows["年齡（出生日期）"].Status);
        Assert.Null(revision.Explanation!.Hits[0].Comparison.Single(r => r.Field == "地址").SubjectValue);
        Assert.Contains(table.Single(t => t.Name == "代碼").Rows, r => (string)r[0]! == "UNCERTAIN");
    }

    // What the Case was given and could not read: the rows by line, the named pages by count; neither row where all was read.
    [Fact]
    public void The_report_and_the_explanation_say_what_was_not_read()
    {
        IReadOnlyList<RequestedPage> pages = [new(PageId.Of("https://news.example.test/1"), PageStatus.Read, PageOutcome.Pinned),
            new(PageId.Of("https://news.example.test/2"), PageStatus.Refused, PageOutcome.PageNotRead), new(PageId.Of("https://news.example.test/3"), PageStatus.Pending)];
        var unseen = PairRevision().Result with { RequestedPages = pages, UnreadCandidateRows = [8, 11] };
        var record = new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, 1, 1, T0, T0);
        Dictionary<string, object?> About(CaseAnalysis result) => CaseReport.Of(record, PairRevision() with { Result = result }, ReportView.Summary).Tables[0].Rows
            .Where(r => (string?)r[0] == "案件").ToDictionary(r => (string)r[1]!, r => r[2]);

        var about = About(unseen);
        Assert.Equal(("8；11", 2), (about["無法讀取的疑似名單列（案件資訊行號）"], about["案件網址中未讀入的網頁數"]));
        Assert.Equal("案件結果 待審核（REVIEW，revision 1）：1 個 hit，待審核 1 個；案件網址 3 頁中有 2 頁未讀入", about["結論"]);
        var read = About(PairRevision().Result with { RequestedPages = [pages[0]] });
        Assert.Equal("案件結果 待審核（REVIEW，revision 1）：1 個 hit，待審核 1 個", read["結論"]);
        Assert.DoesNotContain(read.Keys, k => k is "無法讀取的疑似名單列（案件資訊行號）" or "案件網址中未讀入的網頁數");

        int? Explained(IReadOnlyList<RequestedPage>? named) => ExplanationBuilder.Build(EmptyInput, new CaseAnalysis([], [], [], RequestedPages: named)).RequestedPagesNotRead;
        Assert.Equal((2, null, null), (Explained(pages), Explained([pages[0]]), Explained(null)));
    }

    // The conclusion, the explanation and the report say alike what the latest search did not read; nothing where it read everything.
    [Theory]
    [InlineData(2, "網頁搜尋不完整，不得視為查無相關網頁（保留的網頁中有 2 頁未讀取）")]
    [InlineData(0, null)]
    [InlineData(null, null)]
    public void A_search_s_unread_pages_are_said_in_the_conclusion_the_explanation_and_the_report(int? notRead, string? said)
    {
        var search = notRead is { } n ? new LatestSearch(new SearchId("s-1"), n) : null;
        var record = new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, 1, 1, T0, T0);
        var revision = PairRevision();
        var about = CaseReport.Of(record, revision with { Result = revision.Result with { LatestSearch = search } }, ReportView.Summary).Tables[0].Rows
            .Where(r => (string?)r[0] == "案件").ToDictionary(r => (string)r[1]!, r => r[2]);

        Assert.Equal("案件結果 待審核（REVIEW，revision 1）：1 個 hit，待審核 1 個" + (said is null ? "" : $"；{said}"), about["結論"]);
        Assert.Equal((said, said is not null), (about.GetValueOrDefault("網頁搜尋"), about.ContainsKey("網頁搜尋")));
        Assert.Equal(said, ExplanationBuilder.Build(EmptyInput, new CaseAnalysis([], [], [], LatestSearch: search)).WebSearch);
    }

    // A later lookup that came to the same wrote no revision: the report names the run it speaks of.
    [Fact]
    public void The_report_names_the_judgment_lookup_it_speaks_of()
    {
        var revision = PairRevision();
        var record = new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, 1, 1, T0, T0);
        IReadOnlyList<object?> Named(JudgmentLookup? lookup) =>
            [.. CaseReport.Of(record, revision with { Result = revision.Result with { JudgmentLookup = lookup } }, ReportView.Summary).Tables[0].Rows.Where(r => (string?)r[1] == "裁判書查詢編號").Select(r => r[2])];

        Assert.Equal(["l-1（此 revision 所載的查詢；之後的查詢若結果相同，不另寫 revision，最近一次見案件摘要的 judgmentLookup）"],
            Named(JudgmentLookup.NotAsked(new LookupId("l-1"), JudgmentLookupGap.NameNotSent)));
        Assert.Empty(Named(null));
    }

    private static readonly CaseInput EmptyInput = new(new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], null, null, [], null, null, null, null, [], []), [],
        new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);

    // The 說明 quality rows count statuses in the statuses' words (user, 2026-12-18).
    [Fact]
    public void Quality_rows_count_in_the_status_words()
    {
        var quality = AnalysisQuality.FromCounts(1, 9, 3, 1, 2, 0, new Dictionary<string, int>());
        var report = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0), PairRevision() with { Quality = quality }, ReportView.Summary);
        var items = report.Tables[0].Rows.Where(r => (string?)r[0] == "品質").Select(r => (string)r[1]!).ToList();

        Assert.Equal(["hit 數", "比對格數", "無資料格數", "無法判定格數", "不一致格數", "無資料率", "無法判定率", "不一致率", "無法評估的名單數"], items);
    }

    // The direction columns name the four directions by their catalog names; CONFLICT reads 不一致 as the status does.
    [Fact]
    public void The_direction_columns_name_the_directions_in_the_catalogs_words() =>
        Assert.Equal(["前提、支持、不一致或中性，寫成名稱（代碼）", "前提、支持、不一致或中性，寫成名稱（代碼）"],
            Report(ReportView.Summary).Tables.Where(t => t.Name is "證據" or "證據分數").Select(t => t.Columns.Single(c => c.Header == "方向").Meaning));

    // 證據 and 證據分數 word a direction and a status as 比對 words a status, name（CODE）, each code in 代碼.
    [Fact]
    public void The_evidence_tables_word_their_directions_and_statuses()
    {
        var agreeing = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0), PairRevision(new PartialDate(1981, 3, 5)), ReportView.Summary).Tables;
        var score = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0), PairRevision(), ReportView.Summary).Tables;
        var evidence = agreeing.Single(t => t.Name == "證據").Rows.Single(r => (string)r[1]! == "DATE_OF_BIRTH");
        var scored = score.Single(t => t.Name == "證據分數").Rows.Where(r => (string)r[2]! is "NATIONALITY" or "DATE_OF_BIRTH").ToDictionary(r => (string)r[2]!, r => (r[3], r[4]));

        Assert.Equal(("支持（SUPPORT）", "一致（EXACT）"), (evidence[2], evidence[3]));
        Assert.Equal(("前提（PREREQUISITE）", "一致（EXACT）"), scored["NATIONALITY"]);
        Assert.Equal(("中性（NEUTRAL）", "無法判定（UNCERTAIN）"), scored["DATE_OF_BIRTH"]);
        Assert.Contains(agreeing.Single(t => t.Name == "代碼").Rows, r => (string)r[0]! == "SUPPORT");
        Assert.Equal(["NEUTRAL", "PREREQUISITE"], score.Single(t => t.Name == "代碼").Rows.Select(r => (string)r[0]!).Where(c => c is "NEUTRAL" or "PREREQUISITE").Order());
    }

    // A strength and a review priority read as a status does, name（CODE）, each in 代碼 under its own kind (2026-12-19): the
    // agreeing full birth date is HIGH support, the nationality a prerequisite of no strength, and a pair whose only
    // non-prerequisite support it is stays stage 3 row 5, review priority NORMAL (identity-rules.md#stage-3-table).
    [Fact]
    public void Strengths_and_review_priorities_are_worded_and_listed_under_their_kinds()
    {
        var tables = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0), PairRevision(new PartialDate(1981, 3, 5)), ReportView.Summary).Tables;
        var evidence = tables.Single(t => t.Name == "證據").Rows.Single(r => (string)r[1]! == "DATE_OF_BIRTH");
        var scored = tables.Single(t => t.Name == "證據分數").Rows.Where(r => (string)r[2]! is "NATIONALITY" or "DATE_OF_BIRTH").ToDictionary(r => (string)r[2]!, r => r[5]);
        var hit = tables.Single(t => t.Name == "命中");
        var codes = tables.Single(t => t.Name == "代碼").Rows.Select(r => ((string)r[0]!, (string)r[1]!, (string)r[2]!)).ToList();

        Assert.Equal("高（HIGH）", evidence[4]);
        Assert.Equal(("無（NONE）", "高（HIGH）"), (scored["NATIONALITY"], scored["DATE_OF_BIRTH"]));
        Assert.Equal("一般（NORMAL）", hit.Rows.Single()[hit.Columns.ToList().FindIndex(c => c.Header == "複核優先序")]);
        Assert.Subset(codes.ToHashSet(), new HashSet<(string, string, string)> { ("HIGH", "EVIDENCE_STRENGTH", "高"), ("NONE", "EVIDENCE_STRENGTH", "無"), ("NORMAL", "REVIEW_PRIORITY", "一般") });
        Assert.DoesNotContain(codes, c => c.Item2 == "PAGE_CATEGORY");
        Assert.Equal("支持強度，寫成名稱（代碼）：唯一 > 高 > 中 > 低 > 無", tables.Single(t => t.Name == "證據").Columns.Single(c => c.Header == "強度").Meaning);
    }

    // A code spelled in several kinds is in 代碼 under the kind its value has, since a bare cell names none (2026-12-19): the
    // pair's REVIEW as identity decision and as result, its evidence groups, the Case status and a news person's identifiers.
    [Fact]
    public void Codes_of_several_kinds_are_listed_under_the_kind_of_their_value()
    {
        var codes = CodesOf(ReportView.Full);

        Assert.Subset(codes, new HashSet<(string, string, string)>
        {
            ("REVIEW", "IDENTITY_DECISION", "待審核"), ("REVIEW", "SCREENING_RESULT", "待審核"), ("GENDER", "EVIDENCE_GROUP", "性別"),
            ("NATIONALITY", "EVIDENCE_GROUP", "國籍"), ("IN_REVIEW", "CASE_STATUS", "審查中"), ("GENDER", "NEWS_IDENTIFIER_KIND", "性別"),
            ("AGE", "NEWS_IDENTIFIER_KIND", "年齡"),
        });
    }

    // A column the summary view leaves out takes its codes with it: the news person's 識別資訊 names its identifier kinds
    // in the full view only.
    [Theory]
    [InlineData(ReportView.Summary, false)]
    [InlineData(ReportView.Full, true)]
    public void A_left_out_column_takes_its_codes_out_of_the_code_table(ReportView view, bool listed) =>
        Assert.Equal(listed, CodesOf(view).Any(c => c.Item2 == "NEWS_IDENTIFIER_KIND"));

    // 說明's lineage prints each Profile's origin as a code; 代碼 names it under its kind.
    [Fact]
    public void Each_profile_origin_of_the_lineage_is_listed_under_its_kind()
    {
        var lineage = new AnalysisLineage([], [new ProfileUse(new("1"), AnalysisLineage.ListDatabase, 2, "h1"), new ProfileUse(new("2"), AnalysisLineage.CaseFiles, null, "h2")],
            "policy", "codes", StoredFormat.Version, "app", new DateOnly(2026, 12, 1), [], "weights", "score");
        var revision = new AnalysisRecord(new CaseId("c1"), 1, ScreeningAssessment.NoHit, new CaseAnalysis([], [], []), null, lineage, null, T0);
        var codes = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0), revision, ReportView.Summary).Tables
            .Single(t => t.Name == "代碼").Rows.Select(r => ((string)r[0]!, (string)r[1]!, (string)r[2]!));

        Assert.Subset(codes.ToHashSet(), new HashSet<(string, string, string)> { ("LIST_DATABASE", "PROFILE_ORIGIN", "名單庫"), ("CASE_FILES", "PROFILE_ORIGIN", "案件檔") });
    }

    [Fact]
    public void A_code_of_a_column_the_table_does_not_have_is_refused() =>
        Assert.Throws<ArgumentException>(() => new ReportTable("t", [new("a", "a", "a")], [], [("b", Core.Cases.Codes.CodeCatalog.Find(Gender.Male))]));

    private static HashSet<(string, string, string)> CodesOf(ReportView view) =>
        CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.InReview, 1, 1, T0, T0),
                PairRevision(new PartialDate(1981, 3, 5), "地檢署起訴被告王大明，男，45歲，涉嫌詐欺。"), view).Tables
            .Single(t => t.Name == "代碼").Rows.Select(r => ((string)r[0]!, (string)r[1]!, (string)r[2]!)).ToHashSet();

    [Fact]
    public void The_changes_table_lists_a_changed_identity_decision_under_its_kind()
    {
        PairChange[] changes = [new(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.IdentityChanged, "REVIEW", "NO_MATCH")];
        var revision = new AnalysisRecord(new CaseId("c1"), 2, ScreeningAssessment.NoHit, new CaseAnalysis([], [], []),
            new CaseExplanation(ScreeningAssessment.NoHit, [], [], [], changes), null, null, T0);
        var codes = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 2, 1, T0, T0), revision, ReportView.Summary).Tables
            .Single(t => t.Name == "代碼").Rows.Select(r => ((string)r[0]!, (string)r[1]!)).Where(c => c.Item2 is "IDENTITY_DECISION" or "PAIR_CHANGE");

        Assert.Equal([("IDENTITY_CHANGED", "PAIR_CHANGE"), ("NO_MATCH", "IDENTITY_DECISION"), ("REVIEW", "IDENTITY_DECISION")], codes.Order());
    }

    // A pair that became a leaning REVIEW reads as every leaning REVIEW does (screening-and-sources.md#leaning-of-a-review).
    [Fact]
    public void The_changes_table_words_a_pair_that_became_a_leaning_REVIEW()
    {
        PairChange[] changes =
        [
            new(new("1"), ProfileKey.Of("DJ:1"), PairChangeKind.ResultChanged, "NO_HIT", "REVIEW", ToLeaning: Leaning.TowardNoMatch),
            new(new("2"), ProfileKey.Of("DJ:2"), PairChangeKind.Added, null, "REVIEW", ToLeaning: Leaning.TowardNoMatch),
            new(new("3"), ProfileKey.Of("DJ:3"), PairChangeKind.Removed, "REVIEW", null, FromLeaning: Leaning.TowardMatch),
        ];
        var revision = new AnalysisRecord(new CaseId("c1"), 2, ScreeningAssessment.Review, new CaseAnalysis([], [], []),
            new CaseExplanation(ScreeningAssessment.Review, [], [], [], changes), null, null, T0);
        var rows = CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 2, 1, T0, T0), revision, ReportView.Summary).Tables.Single(t => t.Name == "變更").Rows;

        Assert.Equal([("不符合（NO_HIT）", "不符合（待審核）（REVIEW）"), (null, "不符合（待審核）（REVIEW）"), ("符合（待審核）（REVIEW）", null)],
            rows.Select(r => ((string?)r[3], (string?)r[4])));
    }

    // A pair whose note quotes both birth dates (the calendar-year pattern): no cell of the summary view holds a date or the
    // customer's name; the full view does.
    [Fact]
    public void No_summary_view_cell_holds_a_compared_value_or_the_customers_name()
    {
        var revision = PairRevision();
        string[] Cells(ReportView view) => [.. CaseReport.Of(new CaseRecord(new CaseId("c1"), "s1", new TriggerEventId("e1"), CaseStatus.Open, 1, 1, T0, T0), revision, view)
            .Tables.SelectMany(t => t.Rows.SelectMany(r => r)).Select(v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "")];
        string[] personal = ["1981-03-05", "1970-03-05", "張文華"];

        Assert.All(personal, value => Assert.Contains(Cells(ReportView.Full), c => c.Contains(value, StringComparison.Ordinal)));
        Assert.All(personal, value => Assert.DoesNotContain(Cells(ReportView.Summary), c => c.Contains(value, StringComparison.Ordinal)));
    }
}
