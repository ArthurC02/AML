using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.Cases;

/// <summary>The explanation restates the recorded facts of invented pairs; it never adds or hides one.</summary>
[Unit(typeof(ExplanationBuilder))]
public class ExplanationTests
{
    private static ComparisonRow Row(HitExplanation h, string field) => h.Comparison.Single(r => r.Field == field);

    [Fact]
    public void A_validated_hard_conflict_on_a_pep_excludes_the_identity_as_on_any_other_list_type()
    {
        // A role from age 9: the validated rule excludes the identity and the PEP pair closes (no blanket human review).
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [],
            [new SourceCategory("Politically Exposed Person (PEP)", null)], [], [new ProfileRole("部長", "某部", new PartialDate(1990, 1))], [], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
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
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [new ProfileRole("董事", "某公司", new PartialDate(1998, 1))], [], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Hits);

        Assert.Equal((ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review), (h.HardConflict, h.IdentityDecision));
        Assert.Equal("硬衝突 IMPOSSIBLE_ROLE_AT_REPORTED_EVENT，規則尚待驗證，不自動排除。除姓名、國籍、性別等前提條件外，沒有任何佐證。", h.Summary.KeyEvidenceOrGaps);
    }

    [Fact]
    public void A_stated_age_keeps_codes_in_difference_and_the_reckoning_in_note()
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [new PartialDate(1980)], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [new(new("1"), "DOC1", "標題", "某報", new PartialDate(2026, 3, 1), "張文華（45歲）涉案。")] }, []);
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
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], dates, ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [Findings.ProfileMultipleDob], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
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
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [new PartialDate(1980)], ["TW"], ["US"],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [new ProfileRelationship(new("2"), "許雅婷", "Wife")], null, [], []);
        var input = new CaseInput(subject, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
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
        var record = new SourceProfile(ProfileKey.Of("DJ:1"), null, ["宏遠投資股份有限公司"], [], [], [], [new SourceCategory("Special Interest Entity (SIE)", "Fraud")],
            [], [], [new ProfileRelationship(new("2"), "張文華", "Director")], null, [], [], RecordType: "Entity");
        var input = new CaseInput(company, [new CandidateRow("宏遠投資股份有限公司", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = record },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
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
