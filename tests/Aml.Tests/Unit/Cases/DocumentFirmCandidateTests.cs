using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using static Aml.Tests.Unit.Cases.FirmOnDocument;
using static Aml.Tests.Unit.Cases.NamedOnDocument;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentCandidates))]
public class DocumentFirmCandidateTests
{
    [Fact]
    public void A_legal_person_s_document_lists_every_firm_party_and_the_ones_whose_name_agrees_are_alerts_reviewed_by_their_own_reason()
    {
        var analysis = CaseAnalyzer.Analyze(Input(Document(Assessed(PageTier.Key, Parties)), Company()), AsOf);

        var firms = Assert.Single(analysis.Documents!).Firms!;
        Assert.Equal(
            [(Key(1), "鼎盛資產管理公司", OrganisationNameLevel.Stem, (int?)6, true, (ProfileKey?)null),
             (Key(2), "宏遠投資股份有限公司", OrganisationNameLevel.Different, null, false, null),
             (Key(3), "鼎盛資產管理股份有限公司高雄分公司", OrganisationNameLevel.Stem, 6, false, Key(1))],
            firms.Select(f => (f.ProfileKey, f.Name, f.NameStatus, f.StemLength, f.Candidate, f.SameAs)));
        Assert.All(analysis.Documents![0].Persons, p => Assert.False(p.Candidate));

        var alert = Assert.Single(analysis.Alerts);
        Assert.Equal((Key(1), "Entity", "鼎盛資產管理公司,鼎盛資產管理股份有限公司高雄分公司", 0),
            (alert.Profile.ProfileKey, alert.Profile.RecordType, string.Join(",", alert.Profile.Names), alert.CandidateRows));
        Assert.True(alert.Profile.Gender is null && alert.Profile.DatesOfBirth.Count == 0 && alert.Profile.Citizenship.Count == 0 && (alert.Profile.Identifications ?? []).Count == 0);
        Assert.Equal((IdentityDecision.Review, ReasonCodes.EntityNameAgreement, (int?)Stage3Rows.PartialSupport, (double?)null),
            (alert.Identity.Decision, Assert.Single(alert.Identity.ReasonCodes), alert.Identity.Stage3Row, alert.Identity.MatchWeight?.Total));
        Assert.Equal((ComparisonStatus.Partial, EvidenceDetails.OrgNameStem), (alert.Identity.Evidence[EvidenceGroup.Name].Status, alert.Identity.Evidence[EvidenceGroup.Name].Detail));
        var c = Assert.Single(alert.Conditions);
        Assert.Equal((ListType.AdverseMedia, ConditionStatus.Unknown, ConditionBasis.PageAssessment, LegalStage.Unknown, SourceConditions.DocumentFirmStageNotRead),
            (c.Type, c.Status, c.Basis, c.LegalStage, Assert.Single(c.ReasonCodes)));
        Assert.Equal((ScreeningAssessment.Review, (ReviewPriority?)ReviewPriority.Normal), (alert.PairResult, alert.ReviewPriority));
    }

    [Fact]
    public void A_document_firm_written_only_in_another_script_is_listed_and_never_an_agreement()
    {
        var analysis = CaseAnalyzer.Analyze(Input(Document(Assessed(PageTier.Key, Parties)), Company("Dingsheng Asset Management Co., Ltd.")), AsOf);

        Assert.Equal(
            [(Key(1), OrganisationNameLevel.CrossScript, (int?)null, false), (Key(2), OrganisationNameLevel.CrossScript, null, false),
             (Key(3), OrganisationNameLevel.CrossScript, null, false)],
            Assert.Single(analysis.Documents!).Firms!.Select(f => (f.ProfileKey, f.NameStatus, f.StemLength, f.Candidate)));
        Assert.Empty(analysis.Alerts);
    }

    [Fact]
    public void Several_forms_of_the_subject_s_firm_on_one_document_are_one_alert()
    {
        var subject = new ScreenedSubject(SubjectRole.Customer, null, ["鼎盛資產管理股份有限公司", "Dingsheng Asset Management Co., Ltd."], null, null, ["TW"], null, null, null, null, [], [],
            PartyType: "法人");
        var assessment = Assessed(PageTier.Key, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm), new PageParty("鼎盛資產管理股份有限公司", PagePartyKind.Firm),
            new PageParty("Dingsheng Asset Management Ltd", PagePartyKind.Firm));
        var analysis = CaseAnalyzer.Analyze(Input(Document(assessment), subject), AsOf);

        Assert.Equal(
            [(Key(1), OrganisationNameLevel.Stem, (int?)6, false, (ProfileKey?)Key(2)),
             (Key(2), OrganisationNameLevel.Full, null, true, null),
             (Key(3), OrganisationNameLevel.Stem, 24, false, Key(2))],
            Assert.Single(analysis.Documents!).Firms!.Select(f => (f.ProfileKey, f.NameStatus, f.StemLength, f.Candidate, f.SameAs)));
        var alert = Assert.Single(analysis.Alerts);
        Assert.Equal((Key(2), "鼎盛資產管理公司|鼎盛資產管理股份有限公司|Dingsheng Asset Management Ltd", EvidenceDetails.OrgNameFull),
            (alert.Profile.ProfileKey, string.Join("|", alert.Profile.Names), alert.Identity.Evidence[EvidenceGroup.Name].Detail));

        var stems = Assessed(PageTier.Key, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm), new PageParty("Dingsheng Asset Management Ltd", PagePartyKind.Firm));
        Assert.Equal(
            [(Key(1), OrganisationNameLevel.Stem, (int?)6, false, (ProfileKey?)Key(2)),
             (Key(2), OrganisationNameLevel.Stem, 24, true, null)],
            Assert.Single(CaseAnalyzer.Analyze(Input(Document(stems), subject), AsOf).Documents!).Firms!.Select(f => (f.ProfileKey, f.NameStatus, f.StemLength, f.Candidate, f.SameAs)));
    }

    [Fact]
    public void Two_different_firms_on_one_document_of_which_one_agrees_are_one_alert_and_no_row_is_the_same_as_another()
    {
        var assessment = Assessed(PageTier.Key, new PageParty("宏遠投資股份有限公司", PagePartyKind.Firm), new PageParty("鼎盛資產管理公司", PagePartyKind.Firm));
        var analysis = CaseAnalyzer.Analyze(Input(Document(assessment), Company()), AsOf);

        Assert.Equal([(Key(1), false, (ProfileKey?)null), (Key(2), true, null)], Assert.Single(analysis.Documents!).Firms!.Select(f => (f.ProfileKey, f.Candidate, f.SameAs)));
        Assert.Equal([Key(2)], analysis.Alerts.Select(h => h.Profile.ProfileKey));
    }

    [Theory]
    [InlineData(PageTier.NotNegative, ConditionStatus.NotHit, "PAGE_ASSESSED_NOT_NEGATIVE")]
    [InlineData(PageTier.Key, ConditionStatus.Unknown, "DOCUMENT_FIRM_STAGE_NOT_READ")]
    [InlineData(PageTier.Counted, ConditionStatus.Unknown, "DOCUMENT_FIRM_STAGE_NOT_READ")]
    public void A_document_firm_s_condition_is_a_fixed_rule_of_the_document_s_tier(PageTier tier, ConditionStatus status, string code)
    {
        var c = Assert.Single(SourceConditions.FromPageAssessment(Assessed(tier, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm))));
        Assert.Equal((ListType.AdverseMedia, status, ConditionBasis.PageAssessment, LegalStage.Unknown, (AmlRelevance?)null, code),
            (c.Type, c.Status, c.Basis, c.LegalStage, c.AmlRelevance, Assert.Single(c.ReasonCodes)));
    }

    [Fact]
    public void A_document_firm_on_a_page_assessed_not_negative_raises_no_condition()
    {
        var alert = Assert.Single(CaseAnalyzer.Analyze(Input(Document(Assessed(PageTier.NotNegative, new PageParty("鼎盛資產管理公司", PagePartyKind.Firm))), Company()), AsOf).Alerts);
        Assert.Equal((ConditionStatus.NotHit, ScreeningAssessment.NotApplicable, (ReviewPriority?)null), (alert.Conditions[0].Status, alert.PairResult, alert.ReviewPriority));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("unanswered")]
    public void A_page_not_assessed_or_unanswered_gives_a_legal_person_no_firms(string assessment)
    {
        var document = Document(assessment == "none" ? null : new PageAssessment(PageAssessmentStatus.Unanswered, null, false, null, [], "test:0123456789ab"));
        var analysis = CaseAnalyzer.Analyze(Input(document, Company()), AsOf);
        Assert.Null(Assert.Single(analysis.Documents!).Firms);
        Assert.Empty(analysis.Alerts);
    }

    [Fact]
    public void A_judgment_naming_only_persons_and_products_gives_a_legal_person_no_firm_alert()
    {
        var assessment = Assessed(PageTier.Key, new PageParty("王大明", PagePartyKind.Person), new PageParty("鼎盛資產管理公司", PagePartyKind.Person),
            new PageParty("鼎盛保本基金", PagePartyKind.Product));
        var analysis = CaseAnalyzer.Analyze(Input(Document(assessment), Company()), AsOf);

        var document = Assert.Single(analysis.Documents!);
        Assert.Empty(document.Firms!);
        Assert.All(document.Persons, p => Assert.False(p.Candidate));
        Assert.Empty(analysis.Alerts);
    }
}
