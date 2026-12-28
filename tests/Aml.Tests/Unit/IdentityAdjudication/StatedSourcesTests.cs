using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), typeof(FellegiSunter), typeof(NoMatchByWeight))]
public class StatedSourcesTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly PartialDate Reported = new(2026, 11, 20);

    private static ScreenedSubject Customer() =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, Born, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(string name = "張文華", Gender? gender = null) =>
        new(ProfileKey.Of("DJ:1"), gender, [name], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem Item(string text, string? itemId = null) => new(new("1"), itemId, "標題", "某報", Reported, text);

    [Theory]
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DJ:1#news", "張文華（女）涉嫌詐欺。")]
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DOC-7", "DOC-7=張文華（女）涉嫌詐欺。")]
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DJ:1#news", "=張文華（女）涉嫌詐欺。")]
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DJ:1#news,DJ:1#news-2", " =張文華（女）涉嫌詐欺。", " =張文華（女）遭起訴。")]
    [InlineData("STATED_BIRTH_DATE", "NEWS_BIRTH_DATE_AGREES", "DJ:1#news", "張文華（民國69年5月20日生）涉嫌詐欺。", "張文華（民國70年1月1日生）遭起訴。")]
    [InlineData("STATED_AGE", "AGE_DIFFERENCE_AT_REPORT", "DJ:1#news-2", "張文華（46歲）涉嫌詐欺。", "張文華（60歲）遭起訴。")]
    [InlineData("STATED_BIRTH_DATE", "NEWS_BIRTH_DATE_DIFFERENCE", "DJ:1#news,DJ:1#news-3", "張文華（民國70年1月1日生）涉嫌詐欺。", "張文華涉嫌詐欺。", "張文華（民國70年2月1日生）遭起訴。")]
    [InlineData("STATED_AGE", "AGE_COMPATIBLE_AT_REPORT", "DJ:1#news-2", "張文華涉嫌詐欺。", "張文華（45歲）遭起訴。")]
    [InlineData("STATED_BIRTH_DATE", "NEWS_BIRTH_DATE_AMBIGUOUS", "DJ:1#news,DJ:1#news-3", "張文華（民國69年5月20日生）涉嫌詐欺。", "張文華涉嫌詐欺。", "張文華（民國50年3月3日生）遭通緝。")]
    public void Each_stated_evidence_names_the_items_its_outcome_rests_on(string group, string detail, string sources, params string[] texts)
    {
        var news = texts.Select(t => t.Split('=') is [var id, var text] ? Item(text, id) : Item(t)).ToList();
        var e = IdentityDecisionPolicy.Decide(Customer(), Profile(), news).Evidence[EnumCodes.ParseCode<EvidenceGroup>(group)];
        Assert.Equal((detail, sources), (e.Detail, string.Join(",", e.Sources!)));
    }

    [Fact]
    public void Without_a_customer_birth_date_every_item_stating_a_date_is_a_source()
    {
        var e = IdentityDecisionPolicy.Decide(Customer() with { DateOfBirth = null }, Profile(),
            [Item("張文華（民國70年1月1日生）涉嫌詐欺。"), Item("張文華涉嫌詐欺。"), Item("張文華（民國69年5月20日生）遭起訴。")]).Evidence[EvidenceGroup.StatedBirthDate];

        Assert.Equal((ComparisonStatus.SubjectMissing, "DJ:1#news,DJ:1#news-3"), (e.Status, string.Join(",", e.Sources!)));
    }

    [Fact]
    public void Evidence_not_read_from_a_text_names_no_source()
    {
        var e = IdentityDecisionPolicy.Decide(Customer(), Profile(), [Item("張文華（女）涉嫌詐欺。")]).Evidence;
        Assert.All(e.Values.Where(v => v.Group is not (EvidenceGroup.StatedGender or EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate)), v => Assert.Null(v.Sources));
    }

    [Theory]
    [InlineData("both differences stated only by item 2", "STATED_GENDER:B;STATED_BIRTH_DATE:B", true)]
    [InlineData("gender by item 1, birth date by item 2", "STATED_GENDER:A;STATED_BIRTH_DATE:B", false)]
    [InlineData("gender by items 1 and 2, birth date by item 2 only", "STATED_GENDER:A|B;STATED_BIRTH_DATE:B", true)]
    [InlineData("a structured negative beside one stated negative", "NATIONALITY:~;STATED_AGE:A", false)]
    [InlineData("a single stated negative", "STATED_AGE:A", true)]
    [InlineData("stated negatives from a news item and a page", "STATED_GENDER:DJ:1#news;STATED_BIRTH_DATE:PAGE-1", false)]
    [InlineData("a stated negative with no source recorded", "STATED_GENDER:-;STATED_BIRTH_DATE:B", true)]
    [InlineData("a stated negative with an empty source", "STATED_GENDER:;STATED_BIRTH_DATE:B", true)]
    [InlineData("a stated negative with a white-space source", "STATED_GENDER: ;STATED_BIRTH_DATE:B", true)]
    [InlineData("a stated negative with a real and a blank source", "STATED_GENDER:A| ;STATED_BIRTH_DATE:B", true)]
    [InlineData("a hint from the notes beside a stated negative", "TEMPORAL_ROLE:DJ:1#notes;STATED_GENDER:A", false)]
    [InlineData("a hint and a stated negative from one item", "TEMPORAL_ROLE:A;STATED_GENDER:A", true)]
    [InlineData("a stated negative with an empty source list", "STATED_GENDER:[];STATED_BIRTH_DATE:B", true)]
    [InlineData("a structured negative at the cut-off", "NATIONALITY:~@-1;STATED_AGE:A", false)]
    [InlineData("a structured negative just above the cut-off", "NATIONALITY:~@-0.99;STATED_AGE:A", true)]
    public void The_negatives_rest_on_one_document_unless_two_supply_them(string _, string negatives, bool closed)
    {
        var e = new Dictionary<EvidenceGroup, Evidence> { [EvidenceGroup.Name] = new(EvidenceGroup.Name, Direction.Prerequisite, ComparisonStatus.Partial) };
        List<MatchWeightTerm> terms = [new("NAME:PARTIAL_NEAR", 0.1, 0.8, -3)];
        foreach (var n in negatives.Split(';'))
        {
            var colon = n.IndexOf(':', StringComparison.Ordinal);
            var at = n.IndexOf('@', StringComparison.Ordinal);
            var (code, sources) = (n[..colon], at < 0 ? n[(colon + 1)..] : n[(colon + 1)..at]);
            var weight = at < 0 ? -3 : double.Parse(n[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture);
            var g = EnumCodes.ParseCode<EvidenceGroup>(code);
            e[g] = new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, null, null,
                sources switch { "~" or "-" => null, "[]" => [], _ => sources.Split('|') });
            terms.Add(new($"{code}:DIFFERENT", 0.1, 0.8, weight));
        }
        var w = new MatchWeight("fs-test", terms.Sum(t => t.Weight), terms);
        Assert.Equal(closed, NoMatchByWeight.NegativesRestOnOneDocument(new(w, e, Profile(), SuspectNationalIds: false, FellegiSunterParameters.Default)));
    }

    [Theory]
    [InlineData(false, true, IdentityDecision.Review, "NEWS_BIRTH_DATE_DIFFERENCE,NEWS_GENDER_DIFFERENCE,NO_BILATERAL_DIRECT_IDENTIFIER,FS_WEIGHT_NEGATIVES_ONE_DOCUMENT,EVIDENCE_AGAINST_WITHOUT_SUPPORT")]
    [InlineData(true, true, IdentityDecision.NoMatch, "FS_WEIGHT_NO_MATCH,NEWS_BIRTH_DATE_DIFFERENCE,NEWS_GENDER_DIFFERENCE,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData(true, false, IdentityDecision.Review, "NEWS_BIRTH_DATE_DIFFERENCE,NEWS_GENDER_DIFFERENCE,NO_BILATERAL_DIRECT_IDENTIFIER,EVIDENCE_AGAINST_WITHOUT_SUPPORT")]
    public void One_article_stating_both_differences_is_one_piece_of_evidence(bool twoArticles, bool lowerThreshold, IdentityDecision decision, string codes)
    {
        NewsItem[] news = twoArticles
            ? [Item("張文懷（女）涉嫌詐欺。"), Item("張文懷（民國70年5月20日生）遭起訴。")]
            : [Item("張文懷（女，民國70年5月20日生）涉嫌詐欺。")];
        var set = lowerThreshold ? FellegiSunterParameters.Default with { Version = "fs-measured-lower", NoMatchAtOrBelow = -7.07 } : null;
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("張文懷"), news, rules: new(matchWeight: set));
        Assert.Equal("NAME:PARTIAL_NEAR,STATED_BIRTH_DATE:DIFFERENT,STATED_GENDER:DIFFERENT",
            string.Join(",", r.MatchWeight!.Terms.Where(t => t.Weight <= -1).Select(t => t.Level)));
        Assert.Equal(-7.925, r.MatchWeight.Total, 3);
        Assert.Equal((decision, (int?)1, (string?)null, codes, lowerThreshold ? "fs-measured-lower" : "fs-synthetic-2-t1"),
            (r.Decision, r.Stage3Row, r.HardConflict, string.Join(",", r.ReasonCodes), r.MatchWeight.ParameterVersion));
        Assert.Equal(twoArticles ? "DJ:1#news|DJ:1#news-2" : "DJ:1#news|DJ:1#news",
            $"{string.Join(",", r.Evidence[EvidenceGroup.StatedGender].Sources!)}|{string.Join(",", r.Evidence[EvidenceGroup.StatedBirthDate].Sources!)}");
    }
}
