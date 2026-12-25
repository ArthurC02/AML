using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// A Profile with several attached news items (新聞資訊_, 新聞資訊1_, 新聞資訊2_ …): the news condition and the explanation
/// read every item (watchlist-and-adverse-information.md#several-news-items); the identity checks' reading is tested in
/// IdentityAdjudication. Invented text; the customer is a man born 1980-05-20 and the Profile has no birth date of its own.
/// </summary>
[Unit(typeof(CaseAnalyzer))]
public class SeveralNewsItemsTests
{
    private static readonly PartialDate Reported = new(2026, 5, 20); // the customer is 46 that day

    private static readonly ScreenedSubject Customer =
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static readonly SourceProfile Profile =
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem Item(string text, PartialDate? on = null, string? doc = null) => new(new("1"), doc, "標題", "某報", on ?? Reported, text);

    // ---- The legal stage across items ----

    private const string Indicts = "張文華涉嫌詐欺，檢方今日起訴張文華。";
    private const string Convicts = "臺北地方法院今天依業務侵占罪判處張文華有期徒刑一年。";
    private const string NoStage = "張文華出席公司活動。";

    private static SourceCondition Adverse(string[] news, params IStageReader[] readers) =>
        Assert.Single(SourceConditions.Determine(Profile, false, NewsStageReading.Read(news, Profile.Names, readers), TestDates.AsOf), c => c.Type == ListType.AdverseMedia);

    private sealed class Reader(string name, Func<string, StageAnswer?> answer) : IStageReader
    {
        public string Name => name;
        public StageAnswer? Read(string text, IReadOnlyList<string> names) => answer(text);
    }

    // One row per cell: the items' texts → the condition's stage and its stage codes (rules only).
    [Theory]
    [InlineData(new[] { Indicts }, LegalStage.Indicted, new string[0])]
    [InlineData(new[] { Indicts, Indicts }, LegalStage.Indicted, new string[0])]
    [InlineData(new[] { NoStage, Indicts }, LegalStage.Indicted, new string[0])] // an item that reads no stage says nothing
    [InlineData(new[] { Indicts, NoStage }, LegalStage.Indicted, new string[0])]
    [InlineData(new[] { NoStage, NoStage }, LegalStage.Unknown, new string[0])]
    [InlineData(new[] { Indicts, Convicts }, LegalStage.Unknown, new[] { NewsStages.NewsItemsDiffer })] // never one item over another
    public void Items_that_read_a_stage_must_read_the_same(string[] news, LegalStage stage, string[] codes)
    {
        var c = Adverse(news);
        Assert.Equal(stage, c.LegalStage);
        Assert.Equal(codes, c.ReasonCodes);
        Assert.Null(c.StageReaders);
    }

    [Fact]
    public void With_models_each_item_is_voted_and_its_readers_are_numbered()
    {
        var models = new IStageReader[] { new Reader("classifier", t => new(t == Indicts ? LegalStage.Indicted : LegalStage.Unknown)), new Reader("llm", t => new(t == Indicts ? LegalStage.Indicted : LegalStage.Unknown)) };
        var c = Adverse([Indicts, NoStage], models);
        Assert.Equal((LegalStage.Indicted, StageBasis.VoteUnanimous), (c.LegalStage, c.LegalStageBasis));
        Assert.Equal([(1, "rules"), (1, "classifier"), (1, "llm"), (2, "rules"), (2, "classifier"), (2, "llm")], c.StageReaders!.Select(r => (r.Item!.Value, r.Reader)));

        // One item alone: its readers carry no number.
        Assert.All(Adverse([Indicts], models).StageReaders!, r => Assert.Null(r.Item));
    }

    [Fact]
    public void A_missing_answer_in_any_item_is_unknown_whatever_the_others_read()
    {
        var models = new IStageReader[] { new Reader("classifier", _ => new(LegalStage.Indicted)), new Reader("llm", t => t == Indicts ? new(LegalStage.Indicted) : null) };
        var c = Adverse([Indicts, NoStage], models);
        Assert.Equal((LegalStage.Unknown, (string?)null), (c.LegalStage, c.LegalStageBasis));
        Assert.Contains(StageVote.ReaderNoAnswer, c.ReasonCodes);
        Assert.Null(c.StageReaders!.Single(r => r is { Item: 2, Reader: "llm" }).Stage);
    }

    // ---- Through the analysis and the explanation ----

    [Fact]
    public void The_explanation_cites_every_item_and_digests_each()
    {
        var input = new CaseInput(Customer, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = Profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [Item(Indicts), Item(Convicts, new PartialDate(2026, 8, 1), doc: "DOC2")] }, []);
        var h = Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 11, 27))).Hits);

        Assert.Equal([("S1", "DJ:1#news", "2026-05-20"), ("S2", "DOC2", "2026-08-01")], h.Sources.Select(s => (s.Ref, s.Id, s.PublishedOn)));
        Assert.True(h.AttachedNews);
        Assert.Equal("某報（2026-05-20）報導「標題」[S1]。", h.NewsDigest!.Summary[0]);
        Assert.Equal("某報（2026-08-01）報導「標題」[S2]。", Assert.Single(h.MoreNewsDigests!).Summary[0]);
        Assert.EndsWith("附加新聞有[S1][S2]。", h.Summary.ExternalData, StringComparison.Ordinal);
        Assert.Contains("ADVERSE_MEDIA（FRAUD；各則附加新聞的法律階段不同（STAGE_NEWS_ITEMS_DIFFER））", h.Summary.ExternalData, StringComparison.Ordinal);
    }
}
