using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.HardConflicts;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.DocumentAgeInputs;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// Implausible age at a dated document, advisory (identity-adjudication.md#implausible-age-at-a-dated-document-advisory) in the
/// score, the explanation and a Case's received pages. The hint itself: Unit/IdentityAdjudication/DocumentAgeTests.
/// </summary>
[Unit(typeof(ScoringRule), typeof(ExplanationBuilder), typeof(CaseAnalyzer))]
public class DocumentAgeCaseTests
{
    private const string Director = "範例地方法院今天判決範例公司負責人林大華、董事張文華等4人各有期徒刑四月。";
    private const string Release = "臺灣高等法院有關105年度上訴字第1234號被告張文華等貪污案件之新聞稿。\n本院審理被告張文華等貪污案件，上訴駁回，於今(9日)宣判。";

    private static IdentityResult Decide(PartialDate dob, params NewsItem[] news) => IdentityDecisionPolicy.Decide(Customer(dob), Profile(), news);

    private static bool Hints(IdentityResult r) => r.Evidence.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail == ReasonCodes.AgeImplausibleAtDocument;

    [Fact]
    public void A_sentenced_director_in_a_list_and_a_defendant_in_a_court_release_are_hinted_and_left_to_review()
    {
        foreach (var text in new[] { Director, Release })
        {
            var r = Decide(Child, Item(text));
            Assert.Equal((IdentityDecision.Review, (string?)null, 1, ReasonCodes.AgeImplausibleAtDocument), (r.Decision, r.HardConflict, r.Stage3Row, r.ReasonCodes[0]));
            Assert.DoesNotContain(ReasonCodes.AgeImplausibleAtDocument, HardConflictGate.ValidatedReasonCodes);
            var t = r.Evidence[EvidenceGroup.TemporalRole];
            Assert.Equal((Direction.Conflict, ReasonCodes.AgeImplausibleAtDocument), (t.Direction, t.Detail));
            Assert.Equal($"第 1 則附加新聞（報導日期 2017-05-09）稱名單人物為「{(text == Director ? "董事" : "被告")}」，當日客戶最多 10 歲；未自動判定，請覆核", t.Note);
            Assert.Equal("DJ:1#news", Assert.Single(t.Sources!)); // the item the hint rests on
            // The evidence score: the hint's row has 0 points, and no veto or note is listed.
            var score = ScoringRule.Identity(r, entityRecord: false);
            Assert.Equal(0m, score.Items.Single(i => i.Of == "TEMPORAL_ROLE").Points);
            Assert.Empty(score.Applied);
            Assert.DoesNotContain(score.Items, i => i.Code == ReasonCodes.AgeImplausibleAtDocument);
        }
    }

    [Fact]
    public void The_explanation_leads_with_the_hint_and_names_it_first_among_the_conflicts()
    {
        var input = new CaseInput(Customer(Child), [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = Profile() },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [Item(Director)] }, []);
        var a = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27));
        var h = Assert.Single(ExplanationBuilder.Build(input, a).Hits);
        Assert.StartsWith("第 1 則附加新聞（報導日期 2017-05-09）稱名單人物為「董事」，當日客戶最多 10 歲；未自動判定，請覆核。相符：", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        Assert.Contains("不一致：附加新聞日期時的年齡", h.Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        // Row 1 REVIEW, as a stated difference: priority LOW (no raised Sanction here).
        Assert.Equal(ReviewPriority.Low, Assert.Single(a.Hits).ReviewPriority);
    }

    [Fact]
    public void A_pair_a_hard_conflict_decides_carries_no_hint()
    {
        var item = Item("被告張文華（45歲）涉嫌詐欺。"); // the stated age concludes STATED_DOB_CONFLICT for a customer of ten
        var input = new CaseInput(Customer(Child), [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = Profile() },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [item] }, []);
        var a = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27));
        var hit = Assert.Single(a.Hits);
        Assert.Equal((IdentityDecision.NoMatch, ReasonCodes.StatedDobConflict), (hit.Identity.Decision, hit.Identity.HardConflict));
        Assert.False(Hints(hit.Identity));
        Assert.DoesNotContain(ReasonCodes.AgeImplausibleAtDocument, hit.Identity.ReasonCodes);
        Assert.DoesNotContain("請覆核", Assert.Single(ExplanationBuilder.Build(input, a).Hits).Summary.AgreementsAndDifferences, StringComparison.Ordinal);
        // The same item without the age: the hint, on row 1.
        Assert.True(Hints(Decide(Child, Item("被告張文華涉嫌詐欺。"))));
    }

    // ---- A received page: its publication date counts, an update date never ----

    private static readonly PageId PageId = PageId.Parse("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef");

    private static PageRecord Page(PartialDate on, PublicationSource source)
    {
        const string text = "〔本報記者／臺北報導〕被告張文華涉嫌詐欺，遭臺北地檢署提起公訴。";
        return new PageRecord(PageId, "https://news.example.test/a/1", PageStatus.Read, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero), null,
            "https://news.example.test/a/1", "text/html", "詐欺案起訴", new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero), "C0FFEE", text,
            PageReadings.Read(PageId, text, null, []).Persons, [])
        { PublishedOn = on, PublishedOnSource = source };
    }

    [Theory]
    [InlineData(PublicationSource.Metadata, true)]
    [InlineData(PublicationSource.UpdateDate, false)]
    public void A_page_counts_by_its_publication_date_only(PublicationSource source, bool hinted)
    {
        var input = new CaseInput(Customer(Child), [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [],
            Pages: [Page(On, source)]);
        var hit = Assert.Single(CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27)).Hits);
        Assert.Equal((IdentityDecision.Review, hinted), (hit.Identity.Decision, Hints(hit.Identity)));
    }
}
