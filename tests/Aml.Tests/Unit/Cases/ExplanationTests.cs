using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.Cases;

/// <summary>The explanation restates recorded facts per Golden Case; it never adds or hides one.</summary>
public class ExplanationTests
{
    private static HitExplanation Hit(string gc, int index = 0)
    {
        var input = TxtCaseReader.Read(GoldenCaseTests.Folder(gc));
        return ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits[index];
    }

    private static readonly string[] FixedOrder = ["中文姓名", "英文姓名", "國籍／所在地國家", "年齡（出生日期）", "性別", "證件號碼／統編", "地址", "職業／任職機構", "其他可識別身分資訊"];

    private static ComparisonRow Row(HitExplanation h, string field) => h.Comparison.Single(r => r.Field == field);

    [Fact]
    public void Comparison_table_has_the_fixed_order_in_every_case()
    {
        foreach (var gc in new[] { "GC-01", "GC-02", "GC-03", "GC-11", "GC-12" })
            Assert.Equal(FixedOrder, Hit(gc).Comparison.Select(r => r.Field));
    }

    [Fact]
    public void GC11_shows_year_only_agreement_variant_names_and_the_gap()
    {
        var h = Hit("GC-11");

        Assert.Equal(1, h.HitNumber);
        Assert.Equal(["鐘仁聲", "钟仁声"], h.MatchedNames);
        Assert.Equal(Exact, Row(h, "中文姓名").Status);
        Assert.Contains("鍾任聲", Row(h, "中文姓名").ProfileValue, StringComparison.Ordinal);
        Assert.Equal(SubjectMissing, Row(h, "其他可識別身分資訊").Status);

        var dob = Row(h, "年齡（出生日期）");
        Assert.Equal("1973-06-12", dob.SubjectValue);
        Assert.Equal("1973、1972", dob.ProfileValue);
        Assert.Equal(Partial, dob.Status);
        Assert.Equal(ReasonCodes.BirthYearMatchFullDateNotComparable, dob.Difference);

        // The document number is masked.
        Assert.Equal("TW_NATIONAL_ID A12*****89", Row(h, "證件號碼／統編").SubjectValue);
        Assert.Contains(Findings.HistoricalAdminDivision, h.DataQualityFindings);
        // Words first, the code after them in brackets.
        Assert.Contains("出生日期（DATE_OF_BIRTH，強度 LOW，出生年相符", h.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
        Assert.Contains("雙方沒有可共同比對的直接識別資料", h.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
        Assert.StartsWith("身分判斷：很可能是同一人（PROBABLE_MATCH，第三階段第 4 列）；對外結果：待審核（REVIEW），複核優先序高（HIGH）；理由：在可得精度內一致（CONSISTENT_AT_AVAILABLE_PRECISION）",
            h.Summary.Conclusion, StringComparison.Ordinal);
    }

    [Fact]
    public void GC12_shows_related_party_no_support_and_reference_number_not_a_document()
    {
        var h = Hit("GC-12");

        Assert.Equal("關聯人（帳戶持有人的法定代理人） 陳志明", h.ScreenedSubject);
        Assert.Empty(h.Support);
        Assert.Equal(SubjectMissing, Row(h, "性別").Status);
        Assert.Equal(ProfileMissing, Row(h, "年齡（出生日期）").Status);
        Assert.Equal("參考號碼 B12*****80", Row(h, "其他可識別身分資訊").SubjectValue);
        Assert.Equal("NOT_A_DOCUMENT", Row(h, "其他可識別身分資訊").Difference);
        Assert.Contains("受僱於 Heng Yuan Life Industry Company Limited", Row(h, "職業／任職機構").ProfileValue, StringComparison.Ordinal);
        Assert.Contains(Findings.PostalCodeOnly, h.DataQualityFindings);
        Assert.Contains(Findings.DuplicatedAddressLine, h.DataQualityFindings);
        Assert.Contains("沒有任何佐證", h.Summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
        Assert.Contains("ADVERSE_MEDIA（FINANCIAL_CRIME、TAX_CRIME；法律階段 INDICTED（依據：階段關鍵詞（STAGE_KEYWORD））", h.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Contains("身分判斷：無法確定是否同一人（REVIEW，第三階段第 6 列）", h.Summary.Conclusion, StringComparison.Ordinal);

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
            s => Assert.Equal(("DJ:90000012#notes", "Watchlist ProfileNotes", "PROFILE_RECORD"), (s.Id, s.Name, s.UsedFor))); // the Profile's notes, after the news
        // No identifier from the source appears unmasked.
        Assert.DoesNotContain("B123456780", System.Text.Json.JsonSerializer.Serialize(h), StringComparison.Ordinal);
    }

    [Fact]
    public void GC01_shows_the_hard_conflict_and_the_dated_role()
    {
        var h = Hit("GC-01");

        Assert.Equal(ReasonCodes.ImpossibleAgeAtReportedEvent, h.HardConflict);
        Assert.Null(h.Stage3Row);
        Assert.Equal("DJ:90000001#notes", Assert.Single(h.Sources).Id); // GC-01 cites no source and has no attached news; its notes are its own
        Assert.Contains("董事長，宏遠投資股份有限公司（1990-07 起）", Row(h, "職業／任職機構").ProfileValue, StringComparison.Ordinal);
        Assert.Equal("硬衝突 IMPOSSIBLE_AGE_AT_REPORTED_EVENT，足以排除。除姓名、國籍、性別等前提條件外，沒有任何佐證。", h.Summary.KeyEvidenceOrGaps);
        Assert.Contains("身分判斷：不是同一人（NO_MATCH，第一階段硬衝突", h.Summary.Conclusion, StringComparison.Ordinal);
    }

    [Fact]
    public void A_validated_hard_conflict_on_a_pep_excludes_the_identity_as_on_any_other_list_type()
    {
        // A role from age 9: the validated rule excludes the identity and the PEP pair closes (no blanket human review).
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile("DJ:1", Gender.Male, ["張文華"], [], ["TW"], [],
            [new SourceCategory("Politically Exposed Person (PEP)", null)], [], [new ProfileRole("部長", "某部", new PartialDate(1990, 1))], [], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = profile },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 4))).Hits);

        Assert.Equal(ReasonCodes.ImpossibleAgeAtReportedEvent, h.HardConflict);
        Assert.Equal("硬衝突 IMPOSSIBLE_AGE_AT_REPORTED_EVENT，足以排除。除姓名、國籍、性別等前提條件外，沒有任何佐證。", h.Summary.KeyEvidenceOrGaps);
        Assert.Equal(ScreeningAssessment.NoHit, h.PairResult);
    }

    [Fact]
    public void A_pending_hard_conflict_is_explained_as_not_closing_the_pair()
    {
        // A director at 17 under the pre-2023 adult age of 20: the role rule fires, but it is not validated, so the pair stays REVIEW.
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile("DJ:1", Gender.Male, ["張文華"], [], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [new ProfileRole("董事", "某公司", new PartialDate(1998, 1))], [], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = profile },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits);

        Assert.Equal((ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review), (h.HardConflict, h.IdentityDecision));
        Assert.Equal("硬衝突 IMPOSSIBLE_ROLE_AT_REPORTED_EVENT，規則尚待驗證，不自動排除。除姓名、國籍、性別等前提條件外，沒有任何佐證。", h.Summary.KeyEvidenceOrGaps);
    }

    [Fact]
    public void GC03_shows_name_match_after_diacritic_folding_and_address_as_soft_difference()
    {
        var h = Hit("GC-03");

        Assert.Equal(Exact, Row(h, "英文姓名").Status);
        Assert.Equal(SubjectMissing, Row(h, "中文姓名").Status);
        var address = Row(h, "地址");
        Assert.Equal(Uncertain, address.Status);
        Assert.Equal("Thôn Example, Xã An Hòa, Tỉnh Example（VN）", address.ProfileValue);
        Assert.Equal("SOFT_DIFFERENCE", address.Difference);
        Assert.Contains("OFFICIAL_WANTED_LIST（法律階段 WANTED（依據：官方通緝名單（STAGE_OFFICIAL_WANTED_LIST）））", h.Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void GC03_lists_what_a_document_or_full_dob_would_change()
    {
        var h = Hit("GC-03");

        Assert.Equal(4, h.Stage3Row);
        // A full DOB that agrees keeps row 4, so it is not listed; one more than two years off is the stage 1 rule (no row).
        Assert.Equal(
            [
                (EvidenceGroup.Document, Assumption.Agree, (int?)null, "DIRECT_DOCUMENT_MATCH"),
                (EvidenceGroup.Document, Assumption.Conflict, 1, ReasonCodes.DocumentIdentityConflict),
                (EvidenceGroup.DateOfBirth, Assumption.Conflict, null, ReasonCodes.FullDobConflict),
            ],
            h.WouldChangeIf.Select(w => (w.Field, w.Assumption, w.Stage3Row, w.ReasonCode)));
        Assert.Equal("若完整出生日期相差逾 2 年：身分判斷為第一階段硬衝突 FULL_DOB_CONFLICT", h.WouldChangeIf[2].Text);
        Assert.Equal("若同類證件相符：身分判斷為證件直接相符 DIRECT_DOCUMENT_MATCH（MATCH）", h.WouldChangeIf[0].Text);
        Assert.All(h.WouldChangeIf, w => Assert.DoesNotContain("REVIEW", w.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void GC12_names_the_profile_cites_sources_by_ref_and_lists_related_parties()
    {
        var h = Hit("GC-12");

        Assert.Contains(h.ProfileName!, Row(h, "中文姓名").ProfileValue + Row(h, "英文姓名").ProfileValue, StringComparison.Ordinal);
        Assert.Equal(["S1", "S2", "S3"], h.Sources.Select(s => s.Ref));
        Assert.Contains("）[S1][S3]判定為", h.Summary.ExternalData, StringComparison.Ordinal); // the Profile's source and its notes
        Assert.EndsWith("附加新聞有[S2]。", h.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Contains(h.RelatedParties, r => r is { Side: "PROFILE", Relation: "Employer" });
    }

    [Fact]
    public void A_stated_age_keeps_codes_in_difference_and_the_reckoning_in_note()
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile("DJ:1", Gender.Male, ["張文華"], [new PartialDate(1980)], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = profile },
            new Dictionary<string, IReadOnlyList<NewsItem>> { ["1"] = [new("1", "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), "張文華（45歲）涉案。")] }, []);
        var dob = Row(Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits), "年齡（出生日期）");

        Assert.Equal($"{ReasonCodes.BirthYearMatchFullDateNotComparable}；{ReasonCodes.AgeCompatibleAtReport}", dob.Difference);
        Assert.Contains("推算 45 歲", dob.Note, StringComparison.Ordinal);
    }

    // The reader's PROFILE_MULTIPLE_DOB (two or more dates) is always a data-quality finding; the birth-date row shows it
    // only when the dates are scattered (three or more, or more than two years apart), where agreeing with one is source
    // ambiguity. Two dates a year apart are not scattered: the row agrees to the day.
    [Theory]
    [InlineData(1981, null, null)]
    [InlineData(1981, 1982, Findings.ProfileMultipleDob)]
    public void Only_scattered_profile_birth_dates_show_the_finding_on_the_birth_date_row(int second, int? third, string? difference)
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        PartialDate[] dates = [new(1980, 5, 20), new(second, 5, 20), .. third is { } t ? new[] { new PartialDate(t, 5, 20) } : []];
        var profile = new SourceProfile("DJ:1", Gender.Male, ["張文華"], dates, ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [Findings.ProfileMultipleDob], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = profile },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits);

        Assert.Equal((Exact, difference), (Row(h, "年齡（出生日期）").Status, Row(h, "年齡（出生日期）").Difference));
        Assert.Contains(Findings.ProfileMultipleDob, h.DataQualityFindings);
    }

    // The bank's nine comparison fields: location country next to nationality, the age on the analysis day, the tax number
    // next to the document, and related people in the ninth row.
    [Fact]
    public void The_nine_fields_show_location_country_age_tax_number_and_related_people()
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null,
            new FieldValue("12345678", ValueState.Present), null, [new Address("戶籍", "臺北市某路1號", null, "TW")], [])
        { Relatives = [new Relative("許雅婷", "配偶")] };
        var profile = new SourceProfile("DJ:1", Gender.Male, ["張文華"], [new PartialDate(1980)], ["TW"], ["US"],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [new ProfileRelationship("2", "許雅婷", "Wife")], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = profile },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf), asOf: new DateOnly(2026, 5, 19)).Hits);

        var country = Row(h, "國籍／所在地國家");
        Assert.Equal(("TW；所在地 TW", "TW；所在地 US", Exact, "所在地國家不同"), (country.SubjectValue, country.ProfileValue, country.Status, country.Note));
        // The day before the 46th birthday; a year-only birth date leaves two ages open.
        Assert.Equal(("1980-05-20（45 歲）", "1980（45～46 歲）"), (Row(h, "年齡（出生日期）").SubjectValue, Row(h, "年齡（出生日期）").ProfileValue));
        // A natural person's tax number is compared with nothing, so it is not shown.
        Assert.Null(Row(h, "證件號碼／統編").SubjectValue);
        var other = Row(h, "其他可識別身分資訊");
        Assert.Equal(("配偶 許雅婷", "Wife 許雅婷", Exact, "SAME_NAMED_RELATIVE:SPOUSE"), (other.SubjectValue, other.ProfileValue, other.Status, other.Difference));
    }

    // A legal person against an organization record: the senior manager both sides name is shown and moves the pair up.
    [Fact]
    public void A_legal_person_with_a_senior_manager_both_sides_name_is_partial_support()
    {
        var company = new ScreenedSubject(SubjectRole.Customer, null, ["宏遠投資股份有限公司"], null, null, ["TW"], null, null,
            new FieldValue("12345678", ValueState.Present), null, [], [], PartyType: "法人")
        { Relatives = [new Relative("張文華", "負責人")] };
        var record = new SourceProfile("DJ:1", null, ["宏遠投資股份有限公司"], [], [], [], [new SourceCategory("Special Interest Entity (SIE)", "Fraud")],
            [], [], [new ProfileRelationship("2", "張文華", "Director")], null, [], [], RecordType: "Entity");
        var input = new CaseInput(company, [new CandidateRow("宏遠投資股份有限公司", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = record },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var h = Assert.Single(ExplanationBuilder.Build(input, analysis).Hits);

        Assert.Equal((IdentityDecision.Review, 5, Aml.Core.Cases.Assessment.ReviewPriority.Normal), (h.IdentityDecision, h.Stage3Row, h.ReviewPriority));
        Assert.Equal([ReasonCodes.EntitySeniorManagerAgreement], h.ReasonCodes);
        Assert.Empty(h.WouldChangeIf);
        var other = Row(h, "其他可識別身分資訊");
        Assert.Equal(("負責人 張文華", "Director 張文華", Exact, "SAME_NAMED_SENIOR_MANAGER"), (other.SubjectValue, other.ProfileValue, other.Status, other.Difference));
        // The company's tax number is its registration number; the record carries none to compare it with.
        Assert.Equal(("統編 123***78", ProfileMissing), (Row(h, "證件號碼／統編").SubjectValue, Row(h, "證件號碼／統編").Status));
    }
}
