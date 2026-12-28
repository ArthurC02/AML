using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Report;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.Unit.Cases.ReportedCase;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CaseReport))]
public class ReportCodeTableTests
{
    private static IEnumerable<(string Code, string Kind, string Name)> Codes(IReadOnlyList<ReportTable> tables) =>
        tables.Single(t => t.Name == "代碼").Rows.Select(r => ((string)r[0]!, (string)r[1]!, (string)r[2]!));

    private static HashSet<(string Code, string Kind, string Name)> CodesOf(ReportView view) =>
        Codes(CaseReport.Of(Record(), PairRevision(new PartialDate(1981, 3, 5), "地檢署起訴被告王大明，男，45歲，涉嫌詐欺。"), view).Tables).ToHashSet();

    [Fact]
    public void Strengths_and_review_priorities_are_worded_and_listed_under_their_kinds()
    {
        var tables = Tables(PairRevision(new PartialDate(1981, 3, 5)));
        var evidence = tables.Single(t => t.Name == "證據").Rows.Single(r => r[1]!.ToString() == "DATE_OF_BIRTH");
        var scored = tables.Single(t => t.Name == "證據分數").Rows.Where(r => r[2]!.ToString() is "NATIONALITY" or "DATE_OF_BIRTH").ToDictionary(r => r[2]!.ToString()!, r => r[5]?.ToString());
        var alert = tables.Single(t => t.Name == "警示");
        var codes = Codes(tables).ToList();

        Assert.Equal("高（HIGH）", evidence[4]?.ToString());
        Assert.Equal(("無（NONE）", "高（HIGH）"), (scored["NATIONALITY"], scored["DATE_OF_BIRTH"]));
        Assert.Equal("一般（NORMAL）", alert.Rows.Single()[alert.Columns.ToList().FindIndex(c => c.Header == "複核優先序")]?.ToString());
        Assert.Subset(codes.ToHashSet(), new HashSet<(string, string, string)> { ("HIGH", "EVIDENCE_STRENGTH", "高"), ("NONE", "EVIDENCE_STRENGTH", "無"), ("NORMAL", "REVIEW_PRIORITY", "一般") });
        Assert.DoesNotContain(codes, c => c.Item2 == "PAGE_CATEGORY");
    }

    [Fact]
    public void The_reason_codes_an_alert_carries_are_listed_in_the_code_table()
    {
        var revision = PairRevision();
        string[] reasons = ["DIRECT_DOCUMENT_MATCH", "UNIQUE_IDENTIFIER_AGREEMENT"];
        var alert = revision.Explanation!.Alerts[0] with { IdentityDecision = IdentityDecision.Match, PairResult = ScreeningAssessment.Hit, ReasonCodes = reasons };
        var tables = CaseReport.Of(Record(), revision with { Explanation = revision.Explanation with { Alerts = [alert] } }, ReportView.Summary).Tables;

        Assert.All(reasons, code => Assert.Contains(tables.Single(t => t.Name == "代碼").Rows, r => (string)r[0]! == code));
    }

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

    [Theory]
    [InlineData(ReportView.Summary, false)]
    [InlineData(ReportView.Full, true)]
    public void A_left_out_column_takes_its_codes_out_of_the_code_table(ReportView view, bool listed) =>
        Assert.Equal(listed, CodesOf(view).Any(c => c.Item2 == "NEWS_IDENTIFIER_KIND"));

    [Fact]
    public void Each_profile_origin_of_the_lineage_is_listed_under_its_kind()
    {
        var revision = CaseRevisions.First(CaseRevisions.Complete, new([], null));
        ProfileUse[] profiles = [new(new("1"), AnalysisLineage.ListDatabase, 2, "h1"), new(new("2"), AnalysisLineage.CaseFiles, null, "h2")];
        var codes = Codes(Tables(revision with { Lineage = revision.Lineage with { Profiles = profiles } }));

        Assert.Subset(codes.ToHashSet(), new HashSet<(string, string, string)> { ("LIST_DATABASE", "PROFILE_ORIGIN", "名單庫"), ("CASE_FILES", "PROFILE_ORIGIN", "案件檔") });
    }

    [Fact]
    public void The_changes_table_lists_a_changed_identity_decision_under_its_kind()
    {
        PairChange[] changes = [new(ProfileKey.Of("DJ:1"), PairChangeKind.IdentityChanged, "REVIEW", "NO_MATCH")];
        var revision = CaseRevisions.First(CaseRevisions.Complete, new([], changes)) with { Revision = 2 };
        var codes = Codes(CaseReport.Of(Record(revision: 2), revision, ReportView.Summary).Tables).Select(c => (c.Code, c.Kind)).Where(c => c.Item2 is "IDENTITY_DECISION" or "PAIR_CHANGE");

        Assert.Equal([("IDENTITY_CHANGED", "PAIR_CHANGE"), ("NO_MATCH", "IDENTITY_DECISION"), ("REVIEW", "IDENTITY_DECISION")], codes.Order());
    }
}
