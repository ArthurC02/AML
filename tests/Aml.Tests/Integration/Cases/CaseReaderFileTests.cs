using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.Cases.Txt;
using static Aml.Tests.EditedCase;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(TxtCaseReader))]
public class CaseReaderFileTests
{
    private const string Id = "90000011";

    private static CaseInput Read(string file, string find, string replace) => new EditedCase("GC-11").Edit(file, find, replace).Read();

    private static ScreenedSubject ReadCustomer(string find, string replace) => Read(Customer, find, replace).Subject;

    private static SourceProfile ReadProfile(string find, string replace) => Read(Profile(Id), find, replace).Profiles[new(Id)];

    private static ComparisonStatus Nationality(CaseInput input) =>
        ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts[0].Comparison.Single(r => r.Field == "國籍／所在地國家").Status;

    [Fact]
    public void TW_and_Taiwan_Province_of_China_do_not_conflict()
    {
        var input = Read(Profile(Id), "1\tCitizenship\tTaiwan", "1\tCitizenship\tTaiwan, Province of China");
        Assert.Equal(["TW"], input.Profiles[new(Id)].Citizenship);
        Assert.Equal(ComparisonStatus.Exact, Nationality(input));
    }

    [Fact]
    public void Unmapped_country_is_ambiguous_and_not_compared()
    {
        var input = Read(Customer, "國籍 1\nTaiwan", "國籍 1\nNarnia");
        Assert.Contains("AMBIGUOUS:國籍 1", input.Subject.Findings.Written());
        Assert.Empty(input.Subject.Nationalities);
        Assert.Equal(ComparisonStatus.SubjectMissing, Nationality(input));

        var profile = ReadProfile("1\tCitizenship\tTaiwan", "1\tCitizenship\tNarnia");
        Assert.Empty(profile.Citizenship);
        Assert.Contains("AMBIGUOUS:Citizenship", profile.Findings.Written());
    }

    [Fact]
    public void Short_profile_rows_are_unparseable_and_the_case_continues()
    {
        var input = Read(Profile(Id), "2\tDate of Birth\t1972", "2\tDate of Birth\t1972\n3\tDate of Death\n1\tDate of Death");
        Assert.Contains("UNPARSEABLE:Date of Death", input.Profiles[new(Id)].Findings.Written());
        Assert.Null(input.Profiles[new(Id)].DateOfDeath);
        Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Alerts);
        Assert.Contains("UNPARSEABLE:國家資料", ReadProfile("3\tResident of\tTaiwan", "3\tResident of").Findings.Written());
    }

    [Theory]
    [InlineData("２０２６年５月７日", 2026, 5, 7)]
    [InlineData("2026年13月7日", null, null, null)]
    [InlineData("1900年1月1日", null, null, null)]
    [InlineData("1989年12月31日", null, null, null)]
    [InlineData("1990年1月1日", 1990, 1, 1)]
    public void News_date_goes_through_the_date_parser(string date, int? year, int? month, int? day) =>
        Assert.Equal(year is null ? null : new PartialDate(year.Value, month, day), Assert.Single(Read(News(Id), "2026 年 5 月 7 日", date).NewsByProfileId[new(Id)]).PublishedOn);

    [Theory]
    [InlineData("-", "PLACEHOLDER_DASH")]
    [InlineData("–", "PLACEHOLDER_DASH")]
    [InlineData("—", "PLACEHOLDER_DASH")]
    [InlineData("－", "PLACEHOLDER_DASH")]
    [InlineData("未提供", "PLACEHOLDER_TEXT")]
    public void A_dash_of_any_width_is_a_dash_placeholder(string value, string finding) =>
        Assert.Contains($"{finding}:本地名稱", new EditedCase("GC-03").Edit(Customer, "本地名稱\n-\n", $"本地名稱\n{value}\n").Read().Subject.Findings.Written());

    [Fact]
    public void Customer_value_line_that_is_a_label_means_blank()
    {
        var subject = ReadCustomer("證件種類\n身分證統一編號\n\n國籍 1", "證件種類\n國籍 1");
        Assert.Null(subject.Identification!.Type);
        Assert.Equal(["TW"], subject.Nationalities);

        var blank = ReadCustomer("國籍 1\nTaiwan\n發照地", "國籍 1\n發照地");
        Assert.Contains("FIELD_BLANK:國籍 1", blank.Findings.Written());
        Assert.Empty(blank.Nationalities);
    }

    [Fact]
    public void Related_party_accepts_half_width_colons_and_multi_line_values()
    {
        var subject = new EditedCase("GC-12").Edit(Related, "國籍 ：\nTaiwan", "國籍:\nTaiwan").Edit(Related, "32556桃園市龍潭區中興里", "32556桃園市龍潭區\n中興里").Read().Subject;
        Assert.Equal(["TW"], subject.Nationalities);
        Assert.Contains(subject.Addresses, a => a.Raw == "32556桃園市龍潭區 中興里１鄰中興路８８巷１２號");
    }

    [Theory]
    [InlineData("NA", "", "PLACEHOLDER_TEXT")]
    [InlineData("Taiwan, Japan", "TW|JP", null)]
    public void Country_cells_use_the_same_rules_for_the_customer_and_related_party(string raw, string expected, string? finding)
    {
        var related = new EditedCase("GC-12").Edit(Related, "國籍 ：\nTaiwan", $"國籍 ：\n{raw}").Read().Subject;
        Assert.All(new[] { (ReadCustomer("國籍 1\nTaiwan", $"國籍 1\n{raw}"), "國籍 1"), (related, "國籍") }, x =>
        {
            var (subject, field) = x;
            Assert.Equal(expected, string.Join("|", subject.Nationalities));
            Assert.Equal(finding is null ? [] : [$"{finding}:{field}"], subject.Findings.Written().Where(f => f.EndsWith($":{field}", StringComparison.Ordinal)));
        });
    }

    [Theory]
    [InlineData("1234567", ValueState.Ambiguous, "MALFORMED")]
    [InlineData("12345678", ValueState.Present, null)]
    public void Tax_id_shorter_than_eight_characters_is_malformed(string value, ValueState state, string? detail) =>
        Assert.Equal(new FieldValue(value, state, detail), ReadCustomer("稅號/統一編號\nF", $"稅號/統一編號\n{value}").TaxId);

    [Theory]
    [InlineData("33041台北市信義區市府路1號", null, "TW", false)]
    [InlineData("33041臺北市信義區市府路1號", null, "TW", false)]
    [InlineData("Thôn Example, Xã An Hòa", null, null, false)]
    [InlineData("Thôn Example, Xã An Hòa", "Viet Nam", "VN", false)]
    [InlineData("Thôn Example, Xã An Hòa", "Taiwan", "TW", true)]
    [InlineData("33041桃園市桃園區中正路１００號", "Viet Nam", "VN", true)]
    public void AUG_03_10_address_country_comes_from_its_field_else_a_taiwan_city_and_a_contradiction_conflicts(string address, string? field, string? country, bool conflict)
    {
        var s = new EditedCase("GC-03").Edit(Contact, "33041桃園市桃園區中正路１００號\n國家\nTaiwan", field is null ? address : $"{address}\n國家\n{field}").Read().Subject;
        var a = Assert.Single(s.Addresses);
        Assert.Equal((country, conflict, conflict), (a.Country, a.Conflict, s.Findings.Written().Contains("FIELD_CONFLICT:永久地址")));
    }
}
