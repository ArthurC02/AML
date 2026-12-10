using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Identity;

/// <summary>
/// The documents a text-read evidence rests on (Evidence.Sources), and the match weight's one-document guard
/// (identity-adjudication.md#calibration-weight): a source is an attached item by the id the explanation lists it by (its
/// document id, else &lt;key&gt;#news, &lt;key&gt;#news-&lt;n&gt;), a received page by its page id. The weight's NO_MATCH needs the
/// informative negative facts beside the name not all to rest on one document. Invented persons: the customer 張文華, a man
/// born 1980-05-20 (民國69年), Taiwanese; the Profile 張文懷, no birth date.
/// </summary>
public class StatedSourcesTests
{
    private static readonly PartialDate Born = new(1980, 5, 20);
    private static readonly PartialDate Reported = new(2026, 11, 20); // the customer is 46 that day

    private static ScreenedSubject Customer() =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, Born, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(string name = "張文華", Gender? gender = null) =>
        new("DJ:1", gender, [name], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem Item(string text, string? documentId = null) => new("1", documentId, "標題", "某報", Reported, text);

    // Each stated evidence names the items whose value its outcome rests on: for an agreement the agreeing ones, for a
    // difference the differing ones; an item with a document id is named by it.
    [Theory]
    // One item: it is the source, as <key>#news, or by its document id.
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DJ:1#news", "張文華（女）涉嫌詐欺。")]
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DOC-7", "DOC-7=張文華（女）涉嫌詐欺。")]
    // An empty or white-space document id is no id: the item is named by its place, never by a blank.
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DJ:1#news", "=張文華（女）涉嫌詐欺。")]
    [InlineData("STATED_GENDER", "NEWS_GENDER_DIFFERENCE", "DJ:1#news,DJ:1#news-2", " =張文華（女）涉嫌詐欺。", " =張文華（女）遭起訴。")]
    // Two items agreeing: both.
    [InlineData("STATED_BIRTH_DATE", "NEWS_BIRTH_DATE_AGREES", "DJ:1#news,DJ:1#news-2", "張文華（民國69年5月20日生）涉嫌詐欺。", "張文華（民國69年5月20日生）遭起訴。")]
    [InlineData("STATED_GENDER", "NEWS_GENDER_AGREES", "DJ:1#news,DJ:1#news-2", "張文華（男）涉嫌詐欺。", "張文華（男）遭起訴。")]
    // One agreeing, one differing: an agreement stands for the birth date, a difference for the age (a far age anywhere stands).
    [InlineData("STATED_BIRTH_DATE", "NEWS_BIRTH_DATE_AGREES", "DJ:1#news", "張文華（民國69年5月20日生）涉嫌詐欺。", "張文華（民國70年1月1日生）遭起訴。")]
    [InlineData("STATED_AGE", "AGE_DIFFERENCE_AT_REPORT", "DJ:1#news-2", "張文華（46歲）涉嫌詐欺。", "張文華（60歲）遭起訴。")]
    // Two items differing: both; an item stating nothing of the fact is no source.
    [InlineData("STATED_BIRTH_DATE", "NEWS_BIRTH_DATE_DIFFERENCE", "DJ:1#news,DJ:1#news-3", "張文華（民國70年1月1日生）涉嫌詐欺。", "張文華涉嫌詐欺。", "張文華（民國70年2月1日生）遭起訴。")]
    [InlineData("STATED_AGE", "AGE_COMPATIBLE_AT_REPORT", "DJ:1#news-2", "張文華涉嫌詐欺。", "張文華（45歲）遭起訴。")]
    // Scattered dates (ambiguous): every item stating a date.
    [InlineData("STATED_BIRTH_DATE", "NEWS_BIRTH_DATE_AMBIGUOUS", "DJ:1#news,DJ:1#news-3", "張文華（民國69年5月20日生）涉嫌詐欺。", "張文華涉嫌詐欺。", "張文華（民國50年3月3日生）遭通緝。")]
    public void Each_stated_evidence_names_the_items_its_outcome_rests_on(string group, string detail, string sources, params string[] texts)
    {
        var news = texts.Select(t => t.Split('=') is [var id, var text] ? Item(text, id) : Item(t)).ToList();
        var e = IdentityDecisionPolicy.Decide(Customer(), Profile(), news).Evidence[EnumCodes.ParseCode<EvidenceGroup>(group)];
        Assert.Equal((detail, sources), (e.Detail, string.Join(",", e.Sources!)));
    }

    // A customer without a birth date: the dates are shown only, and every item stating one is a source.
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

    // The guard as a rule: the informative negative terms (at or below −1) beside the name, each with its evidence's sources
    // ("-" none recorded, "~" not read from a text); closed when one document is a source of every one of them, or one
    // names none; open when a negative comes from a structured field, or no one document supplies all.
    [Theory]
    [InlineData("both differences stated only by item 2", "STATED_GENDER:B;STATED_BIRTH_DATE:B", true)]
    [InlineData("gender by item 1, birth date by item 2", "STATED_GENDER:A;STATED_BIRTH_DATE:B", false)]
    [InlineData("gender by items 1 and 2, birth date by item 2 only", "STATED_GENDER:A|B;STATED_BIRTH_DATE:B", true)]
    [InlineData("a structured negative beside one stated negative", "NATIONALITY:~;STATED_AGE:A", false)]
    [InlineData("a single stated negative", "STATED_AGE:A", true)]
    [InlineData("stated negatives from a news item and a page", "STATED_GENDER:DJ:1#news;STATED_BIRTH_DATE:PAGE-1", false)]
    [InlineData("a stated negative with no source recorded", "STATED_GENDER:-;STATED_BIRTH_DATE:B", true)]
    // A blank source is no recorded source, alone or beside a real one.
    [InlineData("a stated negative with an empty source", "STATED_GENDER:;STATED_BIRTH_DATE:B", true)]
    [InlineData("a stated negative with a white-space source", "STATED_GENDER: ;STATED_BIRTH_DATE:B", true)]
    [InlineData("a stated negative with a real and a blank source", "STATED_GENDER:A| ;STATED_BIRTH_DATE:B", true)]
    [InlineData("a hint from the notes beside a stated negative", "TEMPORAL_ROLE:DJ:1#notes;STATED_GENDER:A", false)]
    [InlineData("a hint and a stated negative from one item", "TEMPORAL_ROLE:A;STATED_GENDER:A", true)]
    // An empty source list is no recorded source ("[]").
    [InlineData("a stated negative with an empty source list", "STATED_GENDER:[];STATED_BIRTH_DATE:B", true)]
    // A structured negative's term at the cut-off −1 is informative and opens the guard; just above it is not ("@" gives the term's weight).
    [InlineData("a structured negative just below the cut-off", "NATIONALITY:~@-1.01;STATED_AGE:A", false)]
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
        Assert.Equal(closed, IdentityDecisionPolicy.NegativesRestOnOneDocument(w, e, FellegiSunterParameters.Default));
    }

    // The second model family's pair: the Profile's name one character off (NAME:PARTIAL_NEAR −2.35), its gender missing,
    // no birth date; the article states a female marker (STATED_GENDER:DIFFERENT −2.30) and a birth date one year off
    // (STATED_BIRTH_DATE:DIFFERENT −3.27, within two years, so no STATED_DOB_CONFLICT): total −7.93, three informative
    // negatives and no support. Under a supplied set with the measured lower threshold −7.07: in ONE article both differences
    // rest on one document, REVIEW, row 1, with FS_WEIGHT_NEGATIVES_ONE_DOCUMENT; in two articles the weight concludes
    // NO_MATCH. The default set has no lower threshold: row 1 decides, neither code.
    [Theory]
    [InlineData(false, true, IdentityDecision.Review, "NEWS_BIRTH_DATE_DIFFERENCE,NEWS_GENDER_DIFFERENCE,NO_BILATERAL_DIRECT_IDENTIFIER,FS_WEIGHT_NEGATIVES_ONE_DOCUMENT")]
    [InlineData(true, true, IdentityDecision.NoMatch, "FS_WEIGHT_NO_MATCH,NEWS_BIRTH_DATE_DIFFERENCE,NEWS_GENDER_DIFFERENCE,NO_BILATERAL_DIRECT_IDENTIFIER")]
    [InlineData(true, false, IdentityDecision.Review, "NEWS_BIRTH_DATE_DIFFERENCE,NEWS_GENDER_DIFFERENCE,NO_BILATERAL_DIRECT_IDENTIFIER")]
    public void One_article_stating_both_differences_is_one_piece_of_evidence(bool twoArticles, bool lowerThreshold, IdentityDecision decision, string codes)
    {
        NewsItem[] news = twoArticles
            ? [Item("張文懷（女）涉嫌詐欺。"), Item("張文懷（民國70年5月20日生）遭起訴。")]
            : [Item("張文懷（女，民國70年5月20日生）涉嫌詐欺。")];
        var set = lowerThreshold ? FellegiSunterParameters.Default with { Version = "fs-measured-lower", NoMatchAtOrBelow = -7.07 } : null;
        var r = IdentityDecisionPolicy.Decide(Customer(), Profile("張文懷"), news, matchWeight: set);
        Assert.Equal("NAME:PARTIAL_NEAR,STATED_BIRTH_DATE:DIFFERENT,STATED_GENDER:DIFFERENT", // evidence-group order
            string.Join(",", r.MatchWeight!.Terms.Where(t => t.Weight <= -1).Select(t => t.Level)));
        Assert.Equal(-7.925, r.MatchWeight.Total, 3);
        Assert.Equal((decision, (int?)1, (string?)null, codes, lowerThreshold ? "fs-measured-lower" : "fs-synthetic-2-t1"),
            (r.Decision, r.Stage3Row, r.HardConflict, string.Join(",", r.ReasonCodes), r.MatchWeight.ParameterVersion));
        Assert.Equal(twoArticles ? "DJ:1#news|DJ:1#news-2" : "DJ:1#news|DJ:1#news",
            $"{string.Join(",", r.Evidence[EvidenceGroup.StatedGender].Sources!)}|{string.Join(",", r.Evidence[EvidenceGroup.StatedBirthDate].Sources!)}");
    }

    // The stored and returned JSON: sources as an array of ids, left out when null; a result stored before the field reads as null.
    [Fact]
    public void Sources_round_trip_and_a_stored_evidence_without_them_reads()
    {
        var with = new Evidence(EvidenceGroup.StatedGender, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.NewsGenderDifference, "新聞所載性別 女", ["DJ:1#news", "PAGE-1"]);
        var json = JsonSerializer.Serialize(with, CaseJson.Options);
        Assert.Contains("\"sources\":[\"DJ:1#news\",\"PAGE-1\"]", json, StringComparison.Ordinal);
        Assert.Equal(with, JsonSerializer.Deserialize<Evidence>(json, CaseJson.Options));

        var without = with with { Sources = null };
        var plain = JsonSerializer.Serialize(without, CaseJson.Options);
        Assert.DoesNotContain("sources", plain, StringComparison.Ordinal);
        Assert.Equal(without, JsonSerializer.Deserialize<Evidence>(plain, CaseJson.Options));

        const string stored = """{"group":"STATED_AGE","direction":"CONFLICT","status":"CONFLICT","strength":"NONE","detail":"AGE_DIFFERENCE_AT_REPORT","note":"x","isSupport":false}""";
        var read = JsonSerializer.Deserialize<Evidence>(stored, CaseJson.Options)!;
        Assert.Equal((EvidenceGroup.StatedAge, ReasonCodes.AgeDifferenceAtReport, (IReadOnlyList<string>?)null), (read.Group, read.Detail, read.Sources));
    }
}
