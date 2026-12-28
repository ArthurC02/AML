using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Tests.EntityInputs;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(ExplanationBuilder), typeof(CaseViews), typeof(CaseAnalyzer))]
public class EntityDecisionCaseTests
{
    [Theory]
    [InlineData(Number, "身分判斷：是同一實體（MATCH）")]
    [InlineData(null, "身分判斷：無法確定是否同一實體")]
    public void Different_organisation_names_are_a_difference_in_the_explanation_never_an_agreement(string? taxId, string conclusion)
    {
        var p = (taxId is null ? Entity() : Entity(Registration(Number))) with { Names = ["宏遠投資股份有限公司"] };
        var input = new CaseInput(Company(taxId), [new CandidateRow(Firm, new("9"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("9")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Alerts);

        var name = Assert.Single(alert.Comparison, r => r.Field == "中文姓名");
        Assert.Equal((Conflict, (string?)null), (name.Status, name.Difference));
        var parts = alert.Summary.AgreementsAndDifferences.Split('；');
        Assert.DoesNotContain("姓名", parts[0], StringComparison.Ordinal);
        Assert.Equal("不一致：中文姓名", parts[1]);
        Assert.StartsWith(conclusion, alert.Summary.Conclusion, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Number, "身分判斷：是同一實體（MATCH）")]
    [InlineData(null, "身分判斷：無法確定是否同一實體")]
    public void A_translated_organisation_name_is_neither_an_agreement_nor_a_difference(string? taxId, string conclusion)
    {
        var p = (taxId is null ? Entity() : Entity(Registration(Number))) with { Names = ["Dingsheng Asset Management Co., Ltd."] };
        var input = new CaseInput(Company(taxId), [new CandidateRow(Firm, new("9"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("9")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Alerts);

        Assert.Equal(ProfileMissing, Assert.Single(alert.Comparison, r => r.Field == "中文姓名").Status);
        Assert.Equal(SubjectMissing, Assert.Single(alert.Comparison, r => r.Field == "英文姓名").Status);
        var parts = alert.Summary.AgreementsAndDifferences.Split('；');
        Assert.DoesNotContain("姓名", parts[0], StringComparison.Ordinal);
        Assert.Equal("不一致：無", parts[1]);
        Assert.StartsWith(conclusion, alert.Summary.Conclusion, StringComparison.Ordinal);
        Assert.DoesNotContain("名稱不完全相同", alert.Summary.Conclusion + alert.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
    }

    [Fact]
    public void The_explanation_words_an_undecided_entity_pair_as_an_entity()
    {
        var input = new CaseInput(Operator(), [new CandidateRow(Firm, new("9"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("9")] = Entity(Registration(Number), ImoNumber(Imo), ImoNumber("9234563")) },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Alerts);
        Assert.StartsWith("身分判斷：很可能是同一實體（PROBABLE_MATCH，第三階段第 2 列）；", alert.Summary.Conclusion, StringComparison.Ordinal);
    }

    [Fact]
    public void The_explanation_names_the_imo_number_as_the_identifier_that_decided()
    {
        var subject = Vessel();
        var input = new CaseInput(subject, [new CandidateRow(Firm, new("9"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("9")] = Ship(ImoNumber(Imo)) with { Names = ["宏遠投資股份有限公司"] } },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var alert = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Alerts);

        Assert.StartsWith("身分判斷：是同一實體（MATCH），名單與受檢對象的船舶 IMO 號碼相同，號碼通過 IMO 檢查碼，雙方沒有其他 IMO 號碼"
            + "（船舶 IMO 號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」；名單 DJ:9「宏遠投資股份有限公司」；依船舶 IMO 號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構））；",
            alert.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal([new EvidenceLine(EvidenceGroup.EntityIdentifier, Exact, Strength.Unique, EvidenceDetails.SameImoNumber)],
            CaseViews.Alert(new CaseId("c"), 1, alert).DecisiveEvidence);
    }
}
