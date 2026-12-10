using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Screening;

/// <summary>
/// Every reader that searches names in news or page text folds its own text and names (extraction-and-normalization.md#text-cleaning):
/// called directly with RAW text, holding a full-width name or a compatibility ideograph (李 U+F9E1), it reads what it reads
/// in the folded text, so a folded name never meets unfolded text.
/// </summary>
public class ReadingFoldDirectCallTests
{
    private const string Li = "\U0000F9E1"; // the compatibility form of 李

    private static SourceProfile Person(string name) =>
        new("DJ:1", null, [name], [], [], [], [new("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static void Same<T>(string raw, Func<string, T> read, T expected)
    {
        Assert.Equal(expected, read(raw));
        Assert.Equal(expected, read(TextFolding.ForReading(raw)));
    }

    [Theory]
    [InlineData("王小華遭判處有期徒刑一年，Ｃｈａｎｇ Ｗｅｎ-ｈｕａ獲判無罪。", "Chang Wen-hua")]
    [InlineData("王小華遭判處有期徒刑一年，Ｃｈａｎｇ Ｗｅｎ-ｈｕａ獲判無罪。", "Ｃｈａｎｇ Ｗｅｎ-ｈｕａ")]
    [InlineData("王小華遭判處有期徒刑一年，" + Li + "小明獲判無罪。", "李小明")]
    public void The_stage_readers(string raw, string name)
    {
        Same(raw, t => Assert.Single(SourceConditions.Determine(Person(name), false, t, TestDates.AsOf)).LegalStage, LegalStage.Acquitted);
        Same(raw, t => LegalStageReading.FromNews(t, [name]).Stage, LegalStage.Acquitted);
    }

    [Fact]
    public void The_ruling_readers()
    {
        var judgment = "被告 " + Li + "小明\n上列被告因詐欺案件，本院判決如下：\n主 文\n" + Li + "小明無罪。\n理 由\n略。";
        Same(judgment, t => RulingReading.Read(t, ["李小明"]).Stage, LegalStage.Acquitted);
        // A release whose case number is written in full-width digits: the release test and the ruling form give one answer.
        var release = "本院１１４年度訴字第１號被告張文華詐欺案件，於今日宣判。\n張文華犯詐欺取財罪，處有期徒刑1年。";
        Same(release, t => (RulingReading.IsCourtRelease(t), RulingForm.Parse(t, ["張文華"])?.Release), (true, (bool?)true));
    }

    [Fact]
    public void The_news_digest() =>
        Same(Li + "小四涉嫌詐欺，" + Li + "小四遭起訴。", t =>
        {
            var p = Assert.Single(NewsDigests.Build(new NewsItem("1", null, "", null, null, t), ["李小四"], "S1")!.People);
            return (p.Name, p.Match, p.Mentions);
        }, ("李小四", NewsMatch.ProfileName, 2));

    [Fact]
    public void The_news_models_reading() =>
        Same(Li + "小四涉嫌詐欺遭起訴。", t =>
            Assert.Single(NewsModelReading.Read(t, ["李小四"], new FakeNewsModel(new Dictionary<string, string> { ["李小四"] = "PER-Suspect" })).Entities) is var e
                ? (e.Name, e.ProfileName) : default, ("李小四", true));

    [Theory]
    [InlineData(Li + "小四（男，４５歲）涉嫌詐欺。", "李小四")]
    [InlineData("Ｃｈａｎｇ Ｗｅｎ-ｈｕａ（男，45歲）涉嫌詐欺。", "Chang Wen-hua")]
    public void The_identifier_reader(string raw, string form) =>
        Same(raw, t => string.Join("|", NewsIdentifiers.Read(t, [form], wholeMentions: true).Select(i => $"{i.Kind}:{i.Text}")), "Gender:男|Age:45歲");

    [Fact]
    public void The_stated_age_reader() => Same(Li + "小四（４５歲）涉嫌詐欺。", t => StatedAges.FindStatedAge(t, ["李小四"]), (int?)45);

    [Fact]
    public void The_age_hint() => Same("範例公司董事" + Li + "小明遭判刑。", t => NewsStated.RoleAChildCannotHold(t, ["李小明"]), "董事");

    [Fact]
    public void The_aml_relevance() =>
        Same("〔記者丙／台北報導〕" + Li + "小明 drunk driving on Carson Street.", t => PredicateOffences.Relevance([], AmlRelevanceStated.Read(t, ["李小明"]), Person("李小明")), AmlRelevance.Unrelated);
}
