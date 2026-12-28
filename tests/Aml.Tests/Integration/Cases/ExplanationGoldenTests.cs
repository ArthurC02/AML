using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(ExplanationBuilder))]
public class ExplanationGoldenTests
{
    private static AlertExplanation Alert(string gc, int index = 0)
    {
        var input = GoldenCaseFiles.Input(gc);
        return ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts[index];
    }

    private static readonly string[] FixedOrder = ["中文姓名", "英文姓名", "國籍／所在地國家", "年齡（出生日期）", "性別", "證件號碼／統編", "地址", "職業／任職機構", "其他可識別身分資訊"];

    private static ComparisonRow Row(AlertExplanation h, string field) => h.Comparison.Single(r => r.Field == field);

    [Fact]
    public void Comparison_table_has_the_fixed_order_in_every_case()
    {
        foreach (var gc in new[] { "GC-01", "GC-02", "GC-03", "GC-11", "GC-12" })
            Assert.Equal(FixedOrder, Alert(gc).Comparison.Select(r => r.Field));
    }

    [Fact]
    public void GC11_shows_year_only_agreement_variant_names_and_the_gap()
    {
        var alert = Alert("GC-11");

        Assert.Equal(1, alert.AlertNumber);
        Assert.Equal(["鐘仁聲", "钟仁声"], alert.MatchedNames);
        Assert.Equal(Exact, Row(alert, "中文姓名").Status);
        Assert.Contains("鍾任聲", Row(alert, "中文姓名").ProfileValue, StringComparison.Ordinal);
        Assert.Equal(SubjectMissing, Row(alert, "其他可識別身分資訊").Status);

        var dob = Row(alert, "年齡（出生日期）");
        Assert.Equal("1973-06-12（53 歲）", dob.SubjectValue);
        Assert.Equal("1973（52～53 歲）、1972（53～54 歲）", dob.ProfileValue);
        Assert.Equal(Partial, dob.Status);
        Assert.Equal(ReasonCodes.BirthYearMatchFullDateNotComparable, dob.Difference);

        Assert.Equal("TW_NATIONAL_ID A12*****89", Row(alert, "證件號碼／統編").SubjectValue);
        Assert.Contains(Findings.HistoricalAdminDivision, alert.DataQualityFindings);
        Assert.Contains("出生日期（DATE_OF_BIRTH，強度 LOW，出生年相符", alert.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
        Assert.Contains("雙方沒有可共同比對的直接識別資料", alert.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
        Assert.StartsWith("身分判斷：很可能是同一人（PROBABLE_MATCH，第三階段第 4 列）；對外結果：待審核（REVIEW），複核優先序高（HIGH）；理由：在可得精度內一致（CONSISTENT_AT_AVAILABLE_PRECISION）",
            alert.Summary.Conclusion, StringComparison.Ordinal);
    }

    [Fact]
    public void GC12_shows_related_party_no_support_and_reference_number_not_a_document()
    {
        var alert = Alert("GC-12");

        Assert.Equal("關聯人（帳戶持有人的法定代理人） 陳志明", alert.ScreenedSubject);
        Assert.Empty(alert.Support);
        Assert.Equal(SubjectMissing, Row(alert, "性別").Status);
        Assert.Equal(ProfileMissing, Row(alert, "年齡（出生日期）").Status);
        Assert.Equal("參考號碼 B12*****80", Row(alert, "其他可識別身分資訊").SubjectValue);
        Assert.Equal("NOT_A_DOCUMENT", Row(alert, "其他可識別身分資訊").Difference);
        Assert.Contains("受僱於 Heng Yuan Life Industry Company Limited", Row(alert, "職業／任職機構").ProfileValue, StringComparison.Ordinal);
        Assert.Contains(Findings.PostalCodeOnly, alert.DataQualityFindings);
        Assert.Contains(Findings.DuplicatedAddressLine, alert.DataQualityFindings);
        Assert.Contains("沒有任何佐證", alert.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
        Assert.Contains("判定為 ADVERSE_MEDIA（FINANCIAL_CRIME、TAX_CRIME；法律階段 INDICTED（依據：階段關鍵詞（STAGE_KEYWORD））", alert.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Contains("身分判斷：無法確定是否同一人（REVIEW，第三階段第 6 列）", alert.Summary.Conclusion, StringComparison.Ordinal);

        AssertSourcesOfGc12(alert);
        Assert.DoesNotContain("B123456780", System.Text.Json.JsonSerializer.Serialize(alert), StringComparison.Ordinal);
    }

    private static void AssertSourcesOfGc12(AlertExplanation h) =>
        Assert.Collection(h.Sources,
            s =>
            {
                Assert.Equal("DJ:90000012#source-1", s.Id);
                Assert.Equal("Liberty Times (Chinese - Traditional)", s.Name);
                Assert.Equal("2026-09-06", s.PublishedOn);
                Assert.Equal("2026-09-10", s.RetrievedOn);
                Assert.Equal("https://global.factiva.com/redir/default.aspx?P=sa&AN=EXAMPLE000000000012", s.Url);
                Assert.Equal("PROFILE_RECORD", s.UsedFor);
            },
            s =>
            {
                Assert.Equal("LIBTOT0020260905EXAMPLE12", s.Id);
                Assert.Equal("自由時報 (繁體)：虛構銷售額 美化5公司財報 助詐貸銀行10億 夫妻求刑18年", s.Name);
                Assert.Equal("2026-09-06", s.PublishedOn);
                Assert.Equal("LEGAL_STAGE", s.UsedFor);
                Assert.True(s.AttachedToProfile);
            },
            s => Assert.Equal(("DJ:90000012#notes", "Watchlist ProfileNotes", "PROFILE_RECORD"), (s.Id, s.Name, s.UsedFor)));

    [Fact]
    public void GC01_shows_the_hard_conflict_and_the_dated_role()
    {
        var alert = Alert("GC-01");

        Assert.Equal(ReasonCodes.ImpossibleAgeAtReportedEvent, alert.HardConflict);
        Assert.Null(alert.Stage3Row);
        Assert.Equal("DJ:90000001#notes", Assert.Single(alert.Sources).Id);
        Assert.Contains("董事長，宏遠投資股份有限公司（1990-07 至 1995-12）", Row(alert, "職業／任職機構").ProfileValue, StringComparison.Ordinal);
        Assert.Equal("硬衝突 IMPOSSIBLE_AGE_AT_REPORTED_EVENT，足以排除。除姓名、國籍、性別等前提條件外，沒有任何佐證。", alert.Summary.KeyEvidenceOrGaps);
        Assert.Contains("身分判斷：不是同一人（NO_MATCH，第一階段硬衝突", alert.Summary.Conclusion, StringComparison.Ordinal);
        Assert.All([alert, Alert("GC-01", 1)], x =>
        {
            Assert.Equal((false, 0), (x.AttachedNews, x.NewsDigests.Count));
            Assert.Contains("判定為 ADVERSE_MEDIA", x.Summary.ExternalData, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void GC03_shows_name_match_after_diacritic_folding_and_address_as_soft_difference()
    {
        var alert = Alert("GC-03");

        Assert.Equal(Exact, Row(alert, "英文姓名").Status);
        Assert.Equal(SubjectMissing, Row(alert, "中文姓名").Status);
        var address = Row(alert, "地址");
        Assert.Equal(Uncertain, address.Status);
        Assert.Equal("Thôn Example, Xã An Hòa, Tỉnh Example（VN）", address.ProfileValue);
        Assert.Equal("SOFT_DIFFERENCE", address.Difference);
        Assert.Equal((false, 0), (alert.AttachedNews, alert.NewsDigests.Count));
        Assert.Contains("判定為 OFFICIAL_WANTED_LIST（法律階段 WANTED（依據：官方通緝名單（STAGE_OFFICIAL_WANTED_LIST）））", alert.Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void GC03_lists_what_a_document_or_full_dob_would_change()
    {
        var alert = Alert("GC-03");

        Assert.Equal(4, alert.Stage3Row);
        Assert.Equal(
            [
                (EvidenceGroup.IdentityDocument, Assumption.Agree, (int?)null, "DIRECT_DOCUMENT_MATCH"),
                (EvidenceGroup.IdentityDocument, Assumption.Conflict, 1, ReasonCodes.DocumentIdentityConflict),
                (EvidenceGroup.DateOfBirth, Assumption.Conflict, null, ReasonCodes.FullDobConflict),
            ],
            alert.WouldChangeIf.Select(w => (w.Field, w.Assumption, w.Stage3Row, w.ReasonCode)));
        Assert.Equal("若完整出生日期相差逾 2 年：身分判斷為第一階段硬衝突 FULL_DOB_CONFLICT", alert.WouldChangeIf[2].Text);
        Assert.Equal("若同類證件相符：身分判斷為證件直接相符 DIRECT_DOCUMENT_MATCH（MATCH）", alert.WouldChangeIf[0].Text);
        Assert.All(alert.WouldChangeIf, w => Assert.DoesNotContain("REVIEW", w.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void GC12_names_the_profile_cites_sources_by_ref_and_lists_relationships()
    {
        var alert = Alert("GC-12");

        Assert.Contains(alert.ProfileName!, Row(alert, "中文姓名").ProfileValue + Row(alert, "英文姓名").ProfileValue, StringComparison.Ordinal);
        Assert.Equal(["S1", "S2", "S3"], alert.Sources.Select(s => s.Ref));
        Assert.Contains("）[S1][S3]判定為", alert.Summary.ExternalData, StringComparison.Ordinal);
        Assert.EndsWith("附加新聞有[S2]。", alert.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Contains(alert.Relationships, r => r is { Side: "PROFILE", Relation: "Employer" });
    }

}
