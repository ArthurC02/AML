using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The news condition's stage and AML relevance read from RAW text holding a full-width name or a compatibility ideograph
/// (李 U+F9E1) are those read from its reading fold (extraction-and-normalization.md#text-cleaning). The readers called
/// directly: Unit/PublicTextReading.
/// </summary>
[Unit(typeof(SourceConditions), typeof(PredicateOffences))]
public class ReadingFoldConditionTests
{
    private const string Li = "\U0000F9E1"; // the compatibility form of 李

    private static SourceProfile Person(string name) =>
        new(ProfileKey.Of("DJ:1"), null, [name], [], [], [], [new("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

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
    public void The_aml_relevance() =>
        Same("〔記者丙／台北報導〕" + Li + "小明 drunk driving on Carson Street.", t => PredicateOffences.Relevance([], AmlRelevanceStated.Read(t, ["李小明"]), Person("李小明")), AmlRelevance.Unrelated);
}
