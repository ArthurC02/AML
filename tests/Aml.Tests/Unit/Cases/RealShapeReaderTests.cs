using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using static Aml.Tests.RealShapeFiles;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(TxtCaseReader))]
public class RealShapeReaderTests
{
    private const string Dates = "日期:\n編號\t類型\t日期\n";

    private static readonly DateOnly BeforeTheListedDate = new(2026, 12, 1);

    private static ScreenedSubject Subject(string customer) => Read(customer: customer).Subject;

    private static string FindingsOf(IEnumerable<Finding> findings, string field) => string.Join(',', findings.Written().Where(f => f.EndsWith(":" + field, StringComparison.Ordinal)));

    [Theory]
    [InlineData("False", false, "")]
    [InlineData("True", true, "")]
    [InlineData("-", null, "")]
    [InlineData("Unknown", null, "AMBIGUOUS:已故?")]
    public void Residence_and_the_deceased_flag_are_read_and_decide_nothing(string deceased, bool? read, string finding)
    {
        var p = Of(Profile(deceased: deceased));
        Assert.Equal(["JP"], p.ResidenceCountries!);
        Assert.Equal(["TW"], p.Citizenship);
        Assert.Equal((read, finding), (p.Deceased, string.Join(',', p.Findings)));
    }

    [Fact]
    public void Alias_and_title_are_read_and_a_dash_or_blank_is_none()
    {
        var s = Subject(Customer(title: "董事"));
        Assert.Equal(("董事", $"{Hant}|CHUNG YU LAN|LAN LAN"), (s.Title, string.Join('|', s.Names)));

        var none = Subject(Customer(alias: "-"));
        Assert.Equal((null, $"{Hant}|CHUNG YU LAN"), (none.Title, string.Join('|', none.Names)));
        Assert.Contains("PLACEHOLDER_DASH:客戶別名", none.Findings.Written());
        Assert.DoesNotContain(none.Findings.Written(), f => f.Contains("職稱", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("開戶日期\n2015/3/2\n", "2015-03-02", "")]
    [InlineData("開戶日期\n-\n", null, "")]
    [InlineData("開戶日期\n開戶很久了\n", null, "UNPARSEABLE:開戶日期")]
    [InlineData("", null, "")]
    public void The_account_opening_date_is_read_and_an_unparseable_one_is_a_finding(string field, string? expected, string finding)
    {
        var s = Subject(Customer() + field);
        Assert.Equal((expected, finding), (s.AccountOpenedOn?.ToString(), FindingsOf(s.Findings, "開戶日期")));
    }

    [Fact]
    public void An_alias_is_a_customer_name_form_compared_with_the_profile_names()
    {
        var profile = Profile().Replace(NamesRows, "1\tLAN\tLAN\nOSN\t鍾小蘭", StringComparison.Ordinal);
        var with = CaseAnalyzer.Analyze(Read(profile), TestDates.AsOf).Alerts[0].Identity;
        var without = CaseAnalyzer.Analyze(Read(profile, Customer(alias: "-")), TestDates.AsOf).Alerts[0].Identity;
        Assert.Equal((ComparisonStatus.Exact, ComparisonStatus.Partial), (with.Evidence[EvidenceGroup.Name].Status, without.Evidence[EvidenceGroup.Name].Status));
        Assert.DoesNotContain(with.Evidence.Values, v => v.IsSupport);
    }

    [Fact]
    public void A_title_is_shown_with_the_occupation_and_compared_with_nothing()
    {
        var input = Read(customer: Customer(title: "董事"));
        var a = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        Assert.Equal("學生、職稱 董事", ExplanationBuilder.Build(input, a).Alerts[0].Comparison.Single(r => r.Field == "職業／任職機構").SubjectValue);
        Assert.Equal(CaseAnalyzer.Analyze(Read(), TestDates.AsOf).Alerts[0].Identity.Evidence[EvidenceGroup.Employment], a.Alerts[0].Identity.Evidence[EvidenceGroup.Employment]);
    }

    [Theory]
    [InlineData("FEMALE", Gender.Female, "")]
    [InlineData("F", Gender.Female, "")]
    [InlineData("女性", Gender.Female, "")]
    [InlineData("MALE", Gender.Male, "")]
    [InlineData("M", Gender.Male, "")]
    [InlineData("男性", Gender.Male, "")]
    [InlineData("Ｍａｌｅ", Gender.Male, "")]
    [InlineData("2", null, "UNPARSEABLE:性別")]
    [InlineData("先生", null, "UNPARSEABLE:性別")]
    [InlineData("N/A", null, "PLACEHOLDER_TEXT:性別")]
    public void Profile_gender_is_normalized_or_missing_with_a_finding(string raw, Gender? gender, string finding)
    {
        var input = Read(Profile().Replace("性別:\tFemale", $"性別:\t{raw}", StringComparison.Ordinal));
        var profile = input.Profiles[new(Pid)];
        Assert.Equal((gender, finding), (profile.Gender, FindingsOf(profile.Findings, "性別")));
        Assert.Equal(gender == Gender.Male ? ReasonCodes.GenderConflict : null, IdentityDecisionPolicy.Decide(input.Subject, profile).HardConflict);
    }

    [Theory]
    [InlineData("NA", "NA", null, IdentityDecision.Review, "PLACEHOLDER_TEXT:發照地")]
    [InlineData("國家: [NA] Not Available", "NA", null, IdentityDecision.Review, "PLACEHOLDER_TEXT:發照地")]
    [InlineData("NO", "NO", null, IdentityDecision.Review, "AMBIGUOUS:發照地")]
    [InlineData("國家: [XX] Unknown", "Taiwan", null, IdentityDecision.Review, "AMBIGUOUS:發照地")]
    [InlineData("[na] Namibia", "Namibia", "NA", IdentityDecision.Match, "")]
    [InlineData("[NO] Norway", "Norway", "NO", IdentityDecision.Match, "")]
    public void Issuing_country_must_be_resolved_before_document_agreement(string bankValue, string listValue, string? country, IdentityDecision decision, string finding)
    {
        var customer = Customer().Replace("身分證統一編號", "護照", StringComparison.Ordinal).Replace("A223456788", "P00123456", StringComparison.Ordinal).Replace("[TW] Taiwan", bankValue, StringComparison.Ordinal);
        var input = Read(Profile() + $"身分證明:\n編號\t類型\t號碼\t國家\n1\tPassport\tP00123456\t{listValue}\n", customer);
        Assert.Equal((country, finding), (input.Subject.Identification!.Country, FindingsOf(input.Subject.Findings, "發照地")));
        var identity = IdentityDecisionPolicy.Decide(input.Subject, input.Profiles[new(Pid)]);
        Assert.Equal((decision, country is null ? ComparisonStatus.SubjectMissing : ComparisonStatus.Exact), (identity.Decision, identity.Evidence[EvidenceGroup.IdentityDocument].Status));
    }

    [Theory]
    [InlineData("國民身分證", "-", "National ID No.", "Taiwan", IdentityDecision.Match)]
    [InlineData("身份證", "[TW] Taiwan", "身分證統一編號", "Taiwan", IdentityDecision.Match)]
    [InlineData("身分證", "[CN] China", "身分證", "China", IdentityDecision.Review)]
    [InlineData("National ID", "-", "National ID", "Taiwan", IdentityDecision.Review)]
    [InlineData("身分證", "-", "身分證", "-", IdentityDecision.Review)]
    public void The_usual_names_of_the_national_ID_are_one_type_unless_another_country_issued_it(string own, string issued, string listed, string country, IdentityDecision decision)
    {
        var customer = Customer().Replace("A223456788", "A223456781", StringComparison.Ordinal).Replace("身分證統一編號", own, StringComparison.Ordinal).Replace("[TW] Taiwan", issued, StringComparison.Ordinal);
        var input = Read(Profile() + $"身分證明:\n編號\t類型\t號碼\t國家\n1\t{listed}\tA223456781\t{country}\n", customer);

        Assert.Equal(decision, IdentityDecisionPolicy.Decide(input.Subject, input.Profiles[new(Pid)]).Decision);
    }

    [Theory]
    [InlineData("03-Feb-1955", "", "1955-02-03（71 歲）", "FULL_DOB_CONFLICT")]
    [InlineData("Feb 1955", "", "1955-02（71 歲）", "DOB_CONFLICT")]
    [InlineData("03/02/1955", "UNPARSEABLE:Date of Birth", null, "UNPARSEABLE")]
    public void A_listed_birth_date_is_compared_or_said_to_be_unread(string written, string finding, string? shown, string difference)
    {
        var input = Read(Profile() + Dates + $"1\tDate of Birth\t{written}\n");
        var row = ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts[0].Comparison.Single(r => r.Field == "年齡（出生日期）");

        Assert.Equal((finding, shown, difference), (FindingsOf(input.Profiles[new(Pid)].Findings, "Date of Birth"), row.ProfileValue, row.Difference));
    }

    [Fact]
    public void The_explanation_discloses_a_date_excluded_at_analysis_time()
    {
        var input = Read(Profile() + Dates + "1\tDate of Birth\t2026-12-31\n");
        var analysis = CaseAnalyzer.Analyze(input, BeforeTheListedDate);
        Assert.Equal(ComparisonStatus.ProfileMissing, Assert.Single(analysis.Alerts).Identity.Evidence[EvidenceGroup.DateOfBirth].Status);
        var explanation = Assert.Single(ExplanationBuilder.Build(input, analysis, asOf: BeforeTheListedDate).Alerts);
        Assert.Contains("DATE_AFTER_ANALYSIS_DATE:datesOfBirth", explanation.DataQualityFindings);
        Assert.Null(Assert.Single(explanation.Comparison, row => row.Field == "年齡（出生日期）").ProfileValue);
        Assert.DoesNotContain("2026-12-31", explanation.Summary.ExternalData, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_differing_death_rows_are_a_suspect_date_even_when_one_is_after_the_analysis_date()
    {
        var input = Read(Profile(deceased: "True") + Dates + "1\tDate of Death\t1950-01-01\n2\tDate of Death\t2026-12-31\n");
        var identity = Assert.Single(CaseAnalyzer.Analyze(input, BeforeTheListedDate).Alerts).Identity;
        Assert.Equal(IdentityDecision.Review, identity.Decision);
        Assert.Contains(ReasonCodes.SourceQualityDowngrade, identity.ReasonCodes);
        Assert.Equal(["DATE_AFTER_ANALYSIS_DATE:dateOfDeath"], identity.Findings);
        Assert.Contains("AMBIGUOUS:Date of Death", input.Profiles[new(Pid)].Findings.Written());
    }

    [Fact]
    public void Each_candidate_rows_decision_and_reason_are_imported_never_evidence()
    {
        var input = Read();
        Assert.Equal([("是否符合名單", "未符合", Pid, false), ("理由", "年齡不符", Pid, false)], input.ImportedDecisions.Select(d => (d.Field, d.Value, d.ProfileId!.Value, d.IndependentlyVerified)));
        Assert.All(input.Rows, r => Assert.Equal(("未符合", "年齡不符"), (r.LegacyDecision!, r.LegacyReason!)));
    }

    [Theory]
    [InlineData("1\tN/A\tN/A\nOSN\t" + Hant, Hant, "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\t-\t-\nOSN\t" + Hant, Hant, "PLACEHOLDER_DASH:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\t無", "Chung Yu-lan", "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\t00000000\t-\nOSN\t" + Hant, Hant, "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\tA123456789", "Chung Yu-lan", "UNPARSEABLE:主要名稱")]
    [InlineData("1\tYu-lan\tN/A\nOSN\t" + Hant, "Yu-lan|" + Hant, "")]
    [InlineData("1\tUNKNOWN\tChung\nOSN\t" + Hant, "Chung|" + Hant, "")]
    [InlineData("1\tWen-Hua\tNa\nOSN\t" + Hant, "Na Wen-Hua|" + Hant, "")]
    [InlineData("1\tHans\tNull\nOSN\t" + Hant, "Null Hans|" + Hant, "")]
    [InlineData("1\tNone\tChang\nOSN\t" + Hant, "Chang None|" + Hant, "")]
    [InlineData("1\tNone\tNull\nOSN\t" + Hant, Hant, "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\tNa", "Chung Yu-lan", "PLACEHOLDER_TEXT:主要名稱")]
    [InlineData("1\tYu-lan\tChung\nOSN\tOu1Yang2Wen2Hua2Ming2", "Chung Yu-lan|Ou1Yang2Wen2Hua2Ming2", "")]
    [InlineData("1\tYu-lan\tChung\nOSN\t姓名：" + Hant, "Chung Yu-lan|姓名：" + Hant, "")]
    [InlineData("1\tYu-lan\tChung\nOSN\t" + Hant + " / 林美玲", "Chung Yu-lan|" + Hant + " / 林美玲", "")]
    public void A_profile_name_cell_that_is_not_a_name_is_dropped_with_a_finding(string rows, string names, string finding)
    {
        var p = Of(Profile().Replace(NamesRows, rows, StringComparison.Ordinal));
        Assert.Equal((names, finding), (string.Join('|', p.Names), string.Join(',', p.Findings)));
    }

    [Theory]
    [InlineData("UNKNOWN", Hant, Hant + "|CHUNG YU LAN", "PLACEHOLDER_TEXT:客戶別名")]
    [InlineData("LAN LAN", "UNKNOWN", "CHUNG YU LAN|LAN LAN", "PLACEHOLDER_TEXT:本地名稱")]
    [InlineData("LAN LAN", "A123456789", "CHUNG YU LAN|LAN LAN", "UNPARSEABLE:本地名稱")]
    [InlineData("姓名：" + Hant, Hant, Hant + "|CHUNG YU LAN|姓名：" + Hant, "")]
    [InlineData(Hant + " / 林美玲", Hant, Hant + "|CHUNG YU LAN|" + Hant + " / 林美玲", "")]
    public void A_customer_name_that_is_not_a_name_is_dropped_with_a_finding(string alias, string local, string names, string finding)
    {
        var s = Subject(Customer(alias).Replace($"本地名稱\n{Hant}", $"本地名稱\n{local}", StringComparison.Ordinal));
        Assert.Equal((names, finding), (string.Join('|', s.Names), FindingsOf(s.Findings, "本地名稱") + FindingsOf(s.Findings, "客戶別名")));
    }

    [Theory]
    [InlineData("-", "", "PLACEHOLDER_DASH:職位.機構")]
    [InlineData("無", "", "PLACEHOLDER_TEXT:職位.機構")]
    [InlineData("Sample Land Co.", "Sample Land Co.", "")]
    public void A_placeholder_role_organisation_is_read_as_none(string cell, string organization, string finding)
    {
        var p = Of(Profile().Replace("類別:", $"職位:\n編號\t職稱\t機構\t起\t迄\n1\tDirector\t{cell}\t1990/01/01\t-\n類別:", StringComparison.Ordinal));
        var role = Assert.Single(p.Roles);
        Assert.Equal(("Director", organization, new PartialDate(1990, 1, 1), (PartialDate?)null), (role.Title, role.Organization, role.From, role.To));
        Assert.Equal(finding, FindingsOf(p.Findings, "職位.機構"));
    }
}
