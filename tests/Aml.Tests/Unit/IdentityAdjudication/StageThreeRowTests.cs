using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.Stage3;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.SharedKernel.EvidenceDetails;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(Stage3Table), Rule = "identity-rules.md#stage-3-table")]
public class StageThreeRowTests
{
    private const int Row4 = Stage3Rows.ConsistentAtPrecision;
    private const int Row5 = Stage3Rows.PartialSupport;
    private static readonly SourceProfile SameYear = ListedBorn(new PartialDate(1980));
    private static readonly Relative Wife = new("許雅婷", "配偶");
    private static readonly Relative Firm = new(Org, "Shareholder", IsEntity: true);

    private static ScreenedSubject Employed(string? from, string? to) => Customer() with { Employments = [new Employment(Org, null, Date(from), Date(to))] };

    private static SourceProfile Serving(string from, string to) => ListedBorn(Born) with { Roles = [new ProfileRole("經理", Org, Date(from), Date(to))] };

    public static TheoryData<string, ScreenedSubject, SourceProfile, EvidenceGroup, ComparisonStatus, string?, int, IdentityDecision> Pairs() => new()
    {
        { "one of several birth dates agrees", Customer(), ListedBorn(new(1979, 1, 1), Born), EvidenceGroup.DateOfBirth, Exact, null, Row4, ProbableMatch },
        { "a full birth date alone", Customer(), ListedBorn(Born), EvidenceGroup.DateOfBirth, Exact, null, Row4, ProbableMatch },
        { "no employment on either side", Customer(), ListedBorn(Born), EvidenceGroup.Employment, SubjectMissing, null, Row4, ProbableMatch },
        { "surname at the other end", Customer("Chang Wen-hua"), SameYear with { Names = ["Wen-hua Chang"] }, EvidenceGroup.Name, Exact, "NAME_ORDER_VARIANT", Row4, ProbableMatch },
        { "diacritics", Customer("Nguyễn Văn An") with { Nationalities = ["VN"] }, SameYear with { Names = ["Nguyen Van An"], Citizenship = ["VN"] }, EvidenceGroup.Name, Exact, "DIACRITIC_VARIANT", Row4, ProbableMatch },
        { "romanisation variant", Customer("Chang Wen-hua"), SameYear with { Names = ["Zhang Wenhua"] }, EvidenceGroup.Name, Partial, Findings.RomanizationVariant, Row5, Review },
        { "a near name", Customer(), SameYear with { Names = ["張文樺"] }, EvidenceGroup.DateOfBirth, Partial, BirthYearMatchFullDateNotComparable, Row5, Review },
        { "a document of another type", Customer() with { Identification = StatedId }, SameYear with { Identifications = [new("PASSPORT", "300000001", "TW")] }, EvidenceGroup.IdentityDocument, Uncertain, EvidenceDetails.NotComparable, Row4, ProbableMatch },
        { "another employer", Customer() with { Employments = [new Employment("和平商業銀行", null, null, null)] }, SameYear with { Roles = [new ProfileRole("總經理", Org, new(2015))] }, EvidenceGroup.Employment, Uncertain, "DIFFERENT_ORGANIZATION", Row5, Review },
        { "a possible common period", Employed("2015", "2018"), Serving("2018", "2021"), EvidenceGroup.Employment, Uncertain, SameOrganizationPossiblePeriod, Row4, ProbableMatch },
        { "no common period", Employed("2021", null), Serving("2016", "2019"), EvidenceGroup.Employment, Uncertain, SameOrganizationNoCommonPeriod, Row5, Review },
        { "the same employer and period", Employed("2015-03-01", "2019-06-30"), Serving("2016-01-01", "2018-12-31"), EvidenceGroup.Employment, Exact, SameOrganizationSamePeriod, Stage3Rows.StrongSupport, ProbableMatch },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Each_kind_of_support_has_its_row(string pair, ScreenedSubject s, SourceProfile p, EvidenceGroup group, ComparisonStatus status, string? detail, int row, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((pair, status, detail, row, decision), (pair, r.Evidence[group].Status, r.Evidence[group].Detail, r.Stage3Row, r.Decision));
        var first = row switch { Stage3Rows.StrongSupport => StrongSupportCombination, Row4 => ConsistentAtAvailablePrecision, _ => PartialSupportOnly };
        Assert.Equal(first, r.ReasonCodes[0]);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("PASSPORT", "A123456789", false)]
    [InlineData("TW_NATIONAL_ID", "A123456798", true)]
    public void Without_a_document_to_compare_on_both_sides_it_says_so(string? type, string? number, bool compared)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = NationalId }, Listed() with { Identifications = type is null ? [] : [new(type, number!, "TW")] });
        Assert.Equal(compared, !r.ReasonCodes.Contains(NoBilateralDirectIdentifier));
        Assert.Equal((compared, compared), (r.Stage3Row == Stage3Rows.Conflict, r.ReasonCodes[0] == DocumentIdentityConflict));
        if (type is null) Assert.Equal(ProfileMissing, r.Evidence[EvidenceGroup.IdentityDocument].Status);
    }

    [Fact]
    public void A_relative_and_a_related_company_named_on_both_sides_are_support()
    {
        var p = Listed() with { Relationships = [new(new("2"), "許雅婷", "Wife"), new(new("3"), Org, "Shareholder", IsEntity: true)] };
        var r = IdentityDecisionPolicy.Decide(Customer() with { Relatives = [Wife, Firm] }, p);
        Assert.Equal((Strength.Medium, Strength.Low, Row5), (r.Evidence[EvidenceGroup.Relationship].Strength, r.Evidence[EvidenceGroup.CompanyAssociation].Strength, r.Stage3Row));
        Assert.All([Wife with { Relation = "母親" }, Wife with { Name = "許雅晴" }], other =>
            Assert.Equal(Uncertain, IdentityDecisionPolicy.Decide(Customer() with { Relatives = [other] }, p).Evidence[EvidenceGroup.Relationship].Status));
        var person = EvidenceBuilder.Build(Customer() with { Relatives = [Firm] }, Listed() with { Relationships = [new(new("2"), Org, "Shareholder")] });
        Assert.Equal(ProfileMissing, person[EvidenceGroup.CompanyAssociation].Status);
    }

    [Theory]
    [InlineData("台北縣新莊市中華路３５巷８號３樓", "SAME_ADDRESS_NO_PERIOD")]
    [InlineData("臺北市大安區信義路四段1號", "SOFT_DIFFERENCE（Jaccard 0.04，DISSIMILAR）")]
    [InlineData("新北市新莊區中華路35巷10號3樓", "SOFT_DIFFERENCE（Jaccard 0.72，SIMILAR）")]
    public void An_address_without_periods_is_never_support(string listed, string detail)
    {
        var s = Customer() with { Addresses = [new Address("永久地址", "新北市新莊區中華路35巷8號3樓", null, "TW")] };
        var r = IdentityDecisionPolicy.Decide(s, Listed() with { AddressCountries = ["TW"], AddressLines = [listed] });
        Assert.Equal((Uncertain, detail, Stage3Rows.NoSupport), (r.Evidence[EvidenceGroup.Address].Status, r.Evidence[EvidenceGroup.Address].Detail, r.Stage3Row));
    }

    private static readonly SourceProfile Mixed = Listed("張文華", "Chang Wen-hua", "張文樺") with
    {
        Identifications = [new("PASSPORT", "X9876543", "JP"), new("TW_RESIDENT_CERTIFICATE", "A800000014"), Passport with { Number = "P00654321", IssuingCountry = "US" }],
        Roles = [new ProfileRole("經理", Org, new(2010, 1, 1)), new ProfileRole("顧問", "某某股份有限公司", new(2015, 3, 1))],
    };

    private static NewsItem[] Items(string first, string second, int year) => [News(first), News(second, new(year, 3, 1)) with { ItemId = "DOC2" }];

    public static TheoryData<ScreenedSubject, SourceProfile, NewsItem[], string> Ordered() => new()
    {
        { Customer("張文華", "Chang Wen-hua") with { Identification = Passport }, Mixed with { Identifications = [.. Mixed.Identifications!, Passport], DatesOfBirth = [new(1980), Born] },
            Items("張文華涉嫌詐欺。", "張文華（45歲）遭起訴。", 2026), "Match|||DIRECT_DOCUMENT_MATCH,UNIQUE_IDENTIFIER_AGREEMENT" },
        { Customer("張文華", "Chang Wen-hua"), Mixed, Items("張文華（70歲）涉嫌詐欺。", "被告張文華（69歲）遭起訴。", 2025), "NoMatch|STATED_DOB_CONFLICT||STATED_DOB_CONFLICT" },
        { Customer("張文華", "Chang Wen-hua"), Mixed, Items("張文華（70歲）涉嫌詐欺。", "張文華（44歲）遭起訴。", 2025),
            "Review||1|AGE_DIFFERENCE_AT_REPORT,NO_BILATERAL_DIRECT_IDENTIFIER,EVIDENCE_AGAINST_WITHOUT_SUPPORT" },
    };

    [Theory]
    [MemberData(nameof(Ordered))]
    public void The_decision_does_not_depend_on_input_order(ScreenedSubject s, SourceProfile p, NewsItem[] news, string expected)
    {
        Assert.Equal(expected, Outcome(s, p, news));
        AssertSame(Reversed);
        AssertSame(Rotated);

        void AssertSame(Reorder order)
        {
            var (identifications, births, names, roles) = (order.Of(p.Identifications), order.Of(p.DatesOfBirth), order.Of(p.Names), order.Of(p.Roles));
            SourceProfile[] each = [p with { Identifications = identifications }, p with { DatesOfBirth = births }, p with { Names = names }, p with { Roles = roles }];
            Assert.All(each, changed => Assert.Equal(expected, Outcome(s, changed, news)));
            Assert.Equal(expected, Outcome(s, p, order.Of(news)));
            Assert.Equal(expected, Outcome(s, p with { Identifications = identifications, DatesOfBirth = births, Names = names, Roles = roles }, order.Of(news)));
        }
    }

    private sealed record Reorder(bool Reverse)
    {
        internal List<T> Of<T>(IReadOnlyList<T>? list) => Reverse ? [.. (list ?? []).Reverse()] : [.. (list ?? []).Skip(1), .. (list ?? []).Take(1)];
    }

    private static readonly Reorder Reversed = new(Reverse: true);
    private static readonly Reorder Rotated = new(Reverse: false);

    private static string Outcome(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, news, TestDates.AsOf);
        return $"{r.Decision}|{r.HardConflict}|{r.Stage3Row}|{string.Join(",", r.ReasonCodes)}";
    }
}
