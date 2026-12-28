using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.SharedKernel.EvidenceDetails;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(EvidenceBuilder))]
public class SupportEvidenceTests
{
    [Theory]
    [InlineData("SPOUSE", "WIFE,husband,SPOUSE,配偶,妻,夫")]
    [InlineData("PARENT", "FATHER,MOTHER,PARENT,父,母,父親,母親")]
    [InlineData("CHILD", "SON,DAUGHTER,CHILD,子,女,兒子,女兒")]
    [InlineData("SIBLING", "BROTHER,SISTER,SIBLING,兄弟,姊妹")]
    public void Every_relation_label_names_its_relation(string relation, string labels) =>
        Assert.All(labels.Split(','), label => Assert.Equal($"SAME_NAMED_RELATIVE:{relation}", EvidenceBuilder.RelativeEvidence(EvidenceGroup.Relationship,
            [new Relative("許雅婷", label)], [new ProfileRelationship(new("2"), "許雅婷", relation)])?.Detail));

    [Theory]
    [InlineData("2015-03-01", "2019-06-30", "2016-01-01", "2018-12-31", SameOrganizationSamePeriod)]
    [InlineData("2015", "2018", "2018", "2021", SameOrganizationPossiblePeriod)]
    [InlineData("2018-09", "2020-01", "2015", "2018", SameOrganizationPossiblePeriod)]
    [InlineData("2018-09", "2020-01", "2015-01", "2018-03", SameOrganizationNoCommonPeriod)]
    [InlineData("2018-05-01", "2018-05-01", "2018-05-01", "2018-05-01", SameOrganizationSamePeriod)]
    [InlineData("2018", "2020", "2016", null, SameOrganizationPossiblePeriod)]
    [InlineData(null, "2020", "2016", "2019", SameOrganizationNoCommonPeriod)]
    [InlineData(null, null, "2015", "2020-12", "SAME_ORGANIZATION_NO_COMMON_PERIOD")]
    [InlineData("2020", "2018", "2016", "2021", SameOrganizationNoCommonPeriod)]
    [InlineData("2015", "2019", "2019", "2021", SameOrganizationSamePeriod, "2016", "2018")]
    [InlineData("2018-05", "2018", "2018-01-01", "2018-12-31", SameOrganizationSamePeriod)]
    [InlineData("2018-01-01", "2018-12-31", "2018-05", "2018", SameOrganizationSamePeriod)]
    [InlineData("2018", "2020", "2016", "2018-06-30", SameOrganizationPossiblePeriod)]
    [InlineData("2015-01-01", "2018-03-01", "2018-03-01", null, SameOrganizationPossiblePeriod)]
    [InlineData("2018-03-01", null, "2015-01-01", "2018-03-01", SameOrganizationPossiblePeriod)]
    [InlineData("2015", "2018", "2018-06", null, SameOrganizationPossiblePeriod)]
    public void Employment_periods_support_only_when_every_date_reading_overlaps(string? from, string? to, string listedFrom, string? listedTo, string detail,
        string? secondFrom = null, string? secondTo = null)
    {
        ProfileRole[] roles = [new("經理", Org, Date(listedFrom), Date(listedTo)), .. secondFrom is null ? [] : new[] { new ProfileRole("董事", Org, Date(secondFrom), Date(secondTo)) }];
        var e = EvidenceBuilder.EmploymentEvidence(Customer() with { Employments = [new Employment(Org, null, Date(from), Date(to))] }, Listed() with { Roles = roles });
        Assert.Equal(detail == SameOrganizationSamePeriod ? (Direction.Support, Exact, Strength.Medium, detail) : (Direction.Neutral, Uncertain, Strength.None, detail),
            (e.Direction, e.Status, e.Strength, e.Detail));
    }

    [Theory]
    [InlineData("宏遠投資股份有限公司", "宏遠投資股份有限公司", "2015~2016,2020~2021", 2016, 2018)]
    [InlineData("鍾記投資股份有限公司", "鐘記投資股份有限公司", "2021~,2016~", 2015, 2020)]
    [InlineData("鐘記投資股份有限公司", "鍾記投資股份有限公司", "2016~", 2015, 2020)]
    public void A_possible_period_wins_over_a_disjoint_one_and_variant_characters_agree(string employer, string organisation, string periods, int from, int to)
    {
        Employment[] jobs = [.. periods.Split(',').Select(p => p.Split('~')).Select(p => new Employment(employer, null, Date(p[0]), Date(p[1])))];
        var e = EvidenceBuilder.EmploymentEvidence(Customer() with { Employments = jobs }, Listed() with { Roles = [new("經理", organisation, new(from), new(to))] });
        Assert.Equal((Direction.Neutral, Uncertain, Strength.None, SameOrganizationPossiblePeriod), (e.Direction, e.Status, e.Strength, e.Detail));
    }

    [Theory]
    [InlineData("N/A", "N/A", SubjectMissing)]
    [InlineData("Sample Trading Co.", "無", ProfileMissing)]
    [InlineData("Sample Trading Co.", "Sample Trading Co.", Exact)]
    public void A_placeholder_organisation_is_no_employer(string employer, string organisation, ComparisonStatus status)
    {
        var period = new PartialDate(2010, 1, 1);
        var s = Customer() with { Employments = [new Employment(employer, "Director", period, period)] };
        Assert.Equal(status, EvidenceBuilder.EmploymentEvidence(s, Listed() with { Roles = [new ProfileRole("Director", organisation, period, period)] }).Status);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("服務業", NotComparable)]
    public void An_occupation_without_an_employer_is_not_comparable(string? occupation, string? detail)
    {
        var e = EvidenceBuilder.EmploymentEvidence(Customer() with { Occupation = occupation }, Listed() with { Roles = [new ProfileRole("業務經理", Org, new PartialDate(2020))] });
        Assert.Equal((Direction.Neutral, SubjectMissing, detail), (e.Direction, e.Status, e.Detail));
    }

    [Fact]
    public void Several_values_count_when_any_one_agrees()
    {
        var document = EvidenceBuilder.DocumentEvidence(new("PASSPORT", "P001", "TW"), [new("PASSPORT", "P009", "TW"), new("PASSPORT", "P001", "TW")]);
        var relative = EvidenceBuilder.RelativeEvidence(EvidenceGroup.Relationship, [new("王大同", "父親"), new("許雅婷", "妻")],
            [new(new("3"), "王大同", "Son"), new(new("2"), "許雅婷", "Wife")]);
        var other = EvidenceBuilder.OtherIdentifierEvidence("X123", [new OtherIdentifier("Ref", "Y999"), new OtherIdentifier("Ref", "X123")]);
        Assert.Equal((Exact, Strength.Unique), (document.Status, document.Strength));
        Assert.Equal((Exact, "SAME_NAMED_RELATIVE:SPOUSE"), (relative?.Status, relative?.Detail));
        Assert.Equal(Exact, EvidenceBuilder.RelativeEvidence(EvidenceGroup.Relationship, [new("許雅婷", "妻")], [new(new("3"), "王大同", "Father"), new(new("2"), "許雅婷", "Wife")])?.Status);
        Assert.Equal(Exact, other?.Status);
    }

    [Fact]
    public void Missing_sides_are_kept_apart()
    {
        Assert.Equal(SubjectMissing, EvidenceBuilder.OtherIdentifierEvidence(null, [new OtherIdentifier("Ref", "X123")])?.Status);
        Assert.Null(EvidenceBuilder.RelativeEvidence(EvidenceGroup.Relationship, [], []));
        Assert.Null(EvidenceBuilder.Build(Customer(), Listed())[EvidenceGroup.Gender].Detail);
    }

    private static readonly Address Home = new("永久地址", "x", "新北市新莊區中華路35巷8號3樓", "TW");

    [Theory]
    [InlineData("SAME_ADDRESS_NO_PERIOD", "臺北市大安區信義路四段1號|台北縣新莊市中華路３５巷８號３樓")]
    [InlineData("SOFT_DIFFERENCE（Jaccard 0.72，SIMILAR）", "臺北市大安區信義路四段1號|新北市新莊區中華路35巷10號3樓")]
    [InlineData("SOFT_DIFFERENCE", "")]
    public void The_nearest_address_is_the_one_reported(string detail, string lines)
    {
        var s = Customer() with { Addresses = [new("通訊地址", "東京都港区", null, "JP"), Home] };
        Assert.Equal(detail, EvidenceBuilder.AddressEvidence(s, Listed() with { AddressCountries = ["TW"], AddressLines = [.. lines.Split('|', StringSplitOptions.RemoveEmptyEntries)] }).Detail);
    }

    [Fact]
    public void Half_the_words_in_common_is_a_similar_address()
    {
        var s = Customer() with { Addresses = [new("通訊地址", "Alpha Beta", null, "US")] };
        Assert.Equal("SOFT_DIFFERENCE（Jaccard 0.50，SIMILAR）", EvidenceBuilder.AddressEvidence(s, Listed() with { AddressCountries = ["US"], AddressLines = ["Alpha"] }).Detail);
    }

    [Theory]
    [InlineData("個人", "", "PASSPORT:P00123456:TW")]
    [InlineData("公司", "", "PASSPORT:P00123456:TW;REGISTRATION_NUMBER:24536817:TW")]
    [InlineData("公司", "HK", "PASSPORT:P00123456:TW;REGISTRATION_NUMBER:24536817:HK")]
    [InlineData("公司", "Atlantis", "PASSPORT:P00123456:TW;REGISTRATION_NUMBER:24536817:TW")]
    public void The_subject_is_searched_by_its_document_and_a_legal_persons_tax_registration(string partyType, string nationality, string documents)
    {
        var s = Customer("福爾摩沙貿易") with { Nationalities = nationality is "" ? [] : [nationality], Identification = Passport, TaxId = "24536817", PartyType = partyType };
        Assert.Equal(documents, string.Join(";", IdentityDecisionPolicy.SearchIdentifications(s).Select(d => $"{d.Type}:{d.Number}:{d.Country}")));
    }
}
