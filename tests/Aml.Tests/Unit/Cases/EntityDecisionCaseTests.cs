using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.ComparisonStatus;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The entity decision (identity-adjudication.md#direct-entity-identifier-match) in the explanation and the Case view. The
/// decision itself, with the check digits worked by hand: Unit/IdentityAdjudication/EntityDecisionTests. Invented firm
/// 鼎盛資產管理股份有限公司.
/// </summary>
[Unit(typeof(ExplanationBuilder), typeof(CaseViews), typeof(CaseAnalyzer))]
public class EntityDecisionCaseTests
{
    private const string Firm = "鼎盛資產管理股份有限公司";
    private const string Number = "53917462";

    // A registration number as the readers give it: labelled with the source's 證件種類 (a uniform number unless a row says otherwise).
    private static Document Registration(string number, string? country = "TW", string label = "統一編號") =>
        new("REGISTRATION_NUMBER", number, country) { TypeAsWritten = label };

    private static ScreenedSubject Company(string? taxId) =>
        new(SubjectRole.Customer, null, [Firm], null, null, ["TW"], null, null,
            taxId is null ? null : new FieldValue(taxId, ValueState.Present), null, [], [], PartyType: "法人");

    private const string Imo = "9123453";

    private static Document ImoNumber(string number) => new("IMO_NUMBER", number);

    // A subject that is itself a ship: its party type says so (船舶).
    private static ScreenedSubject Vessel(string number = "IMO" + Imo) => Company(null) with { Document = new("IMO_NUMBER", number, "PA"), PartyType = "船舶" };

    // A legal person (法人, not a ship) holding a ship's IMO number: the company that operates it.
    private static ScreenedSubject Operator() => Company(Number) with { Document = new("IMO_NUMBER", "IMO" + Imo, "PA") };

    private static SourceProfile Ship(params Document[] documents) => Entity(documents) with { RecordType = "Vessel" };

    private static SourceProfile Entity(params Document[] documents) =>
        new(ProfileKey.Of("DJ:9"), null, [Firm], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            documents, RecordType: "Entity");

    // A1: names that differ are never listed as agreeing. The explanation lists the Chinese name row under 不一致, never under
    // 相符, beside an equal valid uniform number (MATCH, the names noted) and with no number (REVIEW).
    [Theory]
    [InlineData(Number, "身分判斷：是同一實體（MATCH）")]
    [InlineData(null, "身分判斷：無法確定是否同一實體")]
    public void Different_organisation_names_are_a_difference_in_the_explanation_never_an_agreement(string? taxId, string conclusion)
    {
        var p = (taxId is null ? Entity() : Entity(Registration(Number))) with { Names = ["宏遠投資股份有限公司"] };
        var input = new CaseInput(Company(taxId), [new CandidateRow(Firm, new("9"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("9")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var hit = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Hits);

        var name = Assert.Single(hit.Comparison, r => r.Field == "中文姓名");
        Assert.Equal((Conflict, (string?)null), (name.Status, name.Difference));
        var parts = hit.Summary.AgreementsAndDifferences.Split('；');
        Assert.DoesNotContain("姓名", parts[0], StringComparison.Ordinal);
        Assert.Equal("不一致：中文姓名", parts[1]);
        Assert.StartsWith(conclusion, hit.Summary.Conclusion, StringComparison.Ordinal);
    }

    // A translated name (the subject's only form Chinese, the record's only form Latin) is not compared: neither name row is
    // under 相符 or 不一致 (the 中文姓名 row has no record name, the 英文姓名 row no subject name), and beside an equal valid
    // uniform number the MATCH carries no names-differ note.
    [Theory]
    [InlineData(Number, "身分判斷：是同一實體（MATCH）")]
    [InlineData(null, "身分判斷：無法確定是否同一實體")]
    public void A_translated_organisation_name_is_neither_an_agreement_nor_a_difference(string? taxId, string conclusion)
    {
        var p = (taxId is null ? Entity() : Entity(Registration(Number))) with { Names = ["Dingsheng Asset Management Co., Ltd."] };
        var input = new CaseInput(Company(taxId), [new CandidateRow(Firm, new("9"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("9")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var hit = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Hits);

        Assert.Equal(ProfileMissing, Assert.Single(hit.Comparison, r => r.Field == "中文姓名").Status);
        Assert.Equal(SubjectMissing, Assert.Single(hit.Comparison, r => r.Field == "英文姓名").Status);
        var parts = hit.Summary.AgreementsAndDifferences.Split('；');
        Assert.DoesNotContain("姓名", parts[0], StringComparison.Ordinal);
        Assert.Equal("不一致：無", parts[1]);
        Assert.StartsWith(conclusion, hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.DoesNotContain("名稱不完全相同", hit.Summary.Conclusion + hit.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
    }

    // An entity pair the identifiers leave undecided is worded as an entity, not a person.
    [Fact]
    public void The_explanation_words_an_undecided_entity_pair_as_an_entity()
    {
        var input = new CaseInput(Operator(), [new CandidateRow(Firm, new("9"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("9")] = Entity(Registration(Number), ImoNumber(Imo), ImoNumber("9234563")) },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var hit = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Hits);
        Assert.StartsWith("身分判斷：很可能是同一實體（PROBABLE_MATCH，第三階段第 2 列）；", hit.Summary.Conclusion, StringComparison.Ordinal);
    }

    [Fact]
    public void The_explanation_names_the_imo_number_as_the_identifier_that_decided()
    {
        var subject = Vessel();
        var input = new CaseInput(subject, [new CandidateRow(Firm, new("9"), null, false)],
            new Dictionary<ProfileId, SourceProfile> { [new("9")] = Ship(ImoNumber(Imo)) with { Names = ["宏遠投資股份有限公司"] } },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var hit = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, new DateOnly(2026, 12, 8))).Hits);

        Assert.StartsWith("身分判斷：是同一實體（MATCH），名單與受檢對象的船舶 IMO 號碼相同，號碼通過 IMO 檢查碼，雙方沒有其他 IMO 號碼"
            + "（船舶 IMO 號碼相同，但名稱不完全相同：受檢對象「鼎盛資產管理股份有限公司」；名單 DJ:9「宏遠投資股份有限公司」；依船舶 IMO 號碼判定為同一實體，請留意名稱差異（更名、譯名或分支機構））；",
            hit.Summary.Conclusion, StringComparison.Ordinal);
        Assert.Equal([new EvidenceLine(EvidenceGroup.EntityIdentifier, Exact, Strength.Unique, EvidenceDetails.SameImoNumber)],
            CaseViews.Hit(new CaseId("c"), 1, hit).DecisiveEvidence);
    }
}
