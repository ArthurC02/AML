using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Tests.Unit.Cases.ScreenedPair;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ExplanationBuilder))]
public class ExplanationTests
{
    private static readonly SourceProfile Fraud = Profile("Special Interest Person (SIP)", "Fraud");

    private static ComparisonRow Row(AlertExplanation h, string field) => h.Comparison.Single(r => r.Field == field);

    [Fact]
    public void A_validated_hard_conflict_on_a_pep_excludes_the_identity_as_on_any_other_list_type()
    {
        var input = Input(Subject(), Profile("Politically Exposed Person (PEP)") with { Roles = [new ProfileRole("部長", "某部", new PartialDate(1990, 1))] });
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 4))).Alerts);

        Assert.Equal(ReasonCodes.ImpossibleAgeAtReportedEvent, alert.HardConflict);
        Assert.Equal("硬衝突 IMPOSSIBLE_AGE_AT_REPORTED_EVENT，足以排除。除姓名、國籍、性別等前提條件外，沒有任何佐證。", alert.Summary.KeyEvidenceOrGaps);
        Assert.Equal(ScreeningAssessment.NoHit, alert.PairResult);
    }

    [Fact]
    public void A_pending_hard_conflict_is_explained_as_not_closing_the_pair()
    {
        var input = Input(Subject(), Fraud with { Roles = [new ProfileRole("董事", "某公司", new PartialDate(1998, 1))] });
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts);

        Assert.Equal((ReasonCodes.ImpossibleRoleAtReportedEvent, IdentityDecision.Review), (alert.HardConflict, alert.IdentityDecision));
        Assert.Equal("硬衝突 IMPOSSIBLE_ROLE_AT_REPORTED_EVENT，規則尚待驗證，不自動排除。除姓名、國籍、性別等前提條件外，沒有任何佐證。", alert.Summary.KeyEvidenceOrGaps);
    }

    [Fact]
    public void A_stated_age_keeps_codes_in_difference_and_the_reckoning_in_note()
    {
        var input = Input(Subject(), Fraud with { DatesOfBirth = [new PartialDate(1980)] },
            new NewsItem("DOC1", "標題", "某報", new PartialDate(2026, 3, 1), "張文華（45歲）涉案。"));
        var dob = Row(Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts), "年齡（出生日期）");

        Assert.Equal($"{ReasonCodes.BirthYearMatchFullDateNotComparable}；{ReasonCodes.AgeCompatibleAtReport}", dob.Difference);
        Assert.Contains("推算 45 歲", dob.Note, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1981, null, null)]
    [InlineData(1981, 1982, Findings.ProfileMultipleDob)]
    public void Only_scattered_profile_birth_dates_show_the_finding_on_the_birth_date_row(int second, int? third, string? difference)
    {
        PartialDate[] dates = [new(1980, 5, 20), new(second, 5, 20), .. third is { } t ? new[] { new PartialDate(t, 5, 20) } : []];
        var input = Input(Subject(), Fraud with { DatesOfBirth = dates, Findings = [Finding.ProfileMultipleDob] });
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts);

        Assert.Equal((Exact, difference), (Row(alert, "年齡（出生日期）").Status, Row(alert, "年齡（出生日期）").Difference));
        Assert.Contains(Findings.ProfileMultipleDob, alert.DataQualityFindings);
    }

    [Fact]
    public void The_nine_fields_show_location_country_age_tax_number_and_related_people()
    {
        var subject = Subject() with
        {
            TaxId = "12345678",
            Addresses = [new Address("戶籍", "臺北市某路1號", null, "TW")],
            Relatives = [new Relative("許雅婷", "配偶")],
        };
        var input = Input(subject, Fraud with { DatesOfBirth = [new PartialDate(1980)], AddressCountries = ["US"], Relationships = [new ProfileRelationship(new("2"), "許雅婷", "Wife")] });
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf), asOf: new DateOnly(2026, 5, 19)).Alerts);

        var country = Row(alert, "國籍／所在地國家");
        Assert.Equal(("TW；所在地 TW", "TW；所在地 US", Exact, "所在地國家不同"), (country.SubjectValue, country.ProfileValue, country.Status, country.Note));
        Assert.Equal(("1980-05-20（45 歲）", "1980（45～46 歲）"), (Row(alert, "年齡（出生日期）").SubjectValue, Row(alert, "年齡（出生日期）").ProfileValue));
        Assert.Null(Row(alert, "證件號碼／統編").SubjectValue);
        var other = Row(alert, "其他可識別身分資訊");
        Assert.Equal(("配偶 許雅婷", "Wife 許雅婷", Exact, "SAME_NAMED_RELATIVE:SPOUSE"), (other.SubjectValue, other.ProfileValue, other.Status, other.Difference));
    }

    [Theory]
    [InlineData("董事", 1998, null, "董事，某公司（1998 起）")]
    [InlineData(null, 1998, 2004, "某公司（1998 至 2004）")]
    [InlineData("董事", null, 2004, "董事，某公司（至 2004）")]
    [InlineData("董事", null, null, "董事，某公司")]
    public void A_position_shows_its_organisation_and_the_years_known(string? title, int? from, int? to, string shown) =>
        Assert.Equal(shown, ComparisonWords.Position(title, "某公司", ComparisonWords.Period(from is { } start ? new PartialDate(start) : null, to is { } end ? new PartialDate(end) : null)));

    [Fact]
    public void A_legal_person_with_a_senior_manager_both_sides_name_is_partial_support()
    {
        var company = new ScreenedSubject(SubjectRole.Customer, null, ["宏遠投資股份有限公司"], null, null, ["TW"], null, null,
            "12345678", null, [], [], PartyType: "法人")
        { Relatives = [new Relative("張文華", "負責人")] };
        var record = new SourceProfile(ProfileKey.Of("DJ:1"), null, ["宏遠投資股份有限公司"], [], [], [], [new SourceCategory("Special Interest Entity (SIE)", "Fraud")],
            [], [], [new ProfileRelationship(new("2"), "張文華", "Director")], null, [], [], RecordType: "Entity");
        var input = Input(company, record);
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var alert = Assert.Single(ExplanationBuilder.Build(input, analysis).Alerts);

        Assert.Equal((IdentityDecision.Review, 5, Aml.Core.Cases.Assessment.ReviewPriority.Normal), (alert.IdentityDecision, alert.Stage3Row, alert.ReviewPriority));
        Assert.Equal([ReasonCodes.EntitySeniorManagerAgreement], alert.ReasonCodes);
        Assert.Empty(alert.WouldChangeIf);
        var other = Row(alert, "其他可識別身分資訊");
        Assert.Equal(("負責人 張文華", "Director 張文華", Exact, "SAME_NAMED_SENIOR_MANAGER"), (other.SubjectValue, other.ProfileValue, other.Status, other.Difference));
        Assert.Equal(("統編 123***78", ProfileMissing), (Row(alert, "證件號碼／統編").SubjectValue, Row(alert, "證件號碼／統編").Status));
    }
}
