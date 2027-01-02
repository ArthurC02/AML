using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class JointSentenceTests
{
    [Theory]
    [InlineData("董事長--王大明，跟副總--李小文因為違反公司法跟詐欺罪，都被重判七年有期徒刑。", "Conviction", "Conviction")]
    [InlineData("董事长王大明，跟副总李小文因违反公司法，都被重判七年有期徒刑。", "Conviction", "Conviction")]
    [InlineData("董事長王大明、副總李小文因詐欺罪，均遭判處有期徒刑三年。", "Conviction", "Conviction")]
    [InlineData("王大明、李小文均被判处有期徒刑三年。", "Conviction", "Conviction")]
    [InlineData("王大明則獲刑五年，罰金人民幣十萬元。", "Conviction|Fine", "")]
    [InlineData("王大明获刑三年，罚金人民币五万元。", "Conviction|Fine", "")]
    [InlineData("王大明獲刑三年，並處罰金人民幣五萬元。", "Conviction|Fine", "")]
    [InlineData("王大明獲刑三年，另案罰金十萬元。", "Conviction", "")]
    [InlineData("王大明獲刑三年，李小文被判罰金十萬元。", "Conviction", "Conviction")]
    [InlineData("王大明獲刑三年，公司罰金十萬元。", "Conviction", "")]
    [InlineData("王大明獲刑三年，王大明公司罰金十萬元。", "Conviction", "")]
    [InlineData("王大明獲刑三年，檢方建議罰金十萬元。", "Conviction", "")]
    [InlineData("王大明獲刑三年，撤銷罰金十萬元。", "Conviction", "")]
    [InlineData("王大明獲刑三年，未併科罰金十萬元。", "Conviction", "")]
    [InlineData("王大明獲刑三年，李小文遭起訴，罰金十萬元。", "Conviction", "Indictment")]
    [InlineData("王大明獲刑三年，友人到案，罰金十萬元。", "Conviction", "")]
    [InlineData("王大明、李小文均被判刑，罰金十萬元。", "Conviction", "Conviction")]
    [InlineData("王大明與李小文獲刑三年，罰金十萬元。", "Conviction", "Conviction")]
    [InlineData("王大明等3人獲刑三年，罰金十萬元。", "Conviction", "")]
    [InlineData("王大明等3人獲刑三年，併科罰金十萬元。", "Conviction", "")]
    [InlineData("王大明跟友人獲刑三年，罰金十萬元。", "", "")]
    [InlineData("王大明獲刑三年李小文無罪，罰金十萬元。", "Conviction", "")]
    [InlineData("王大明獲刑三年，罰金十萬元部分撤銷。", "Conviction", "")]
    [InlineData("王大明若獲刑三年，罰金十萬元。", "", "")]
    [InlineData("王大明跟李小文都被判刑三年。", "Conviction", "Conviction")]
    [InlineData("法院今宣判，董事長王大明及副總李小文因詐欺罪，都遭重判七年有期徒刑。", "Conviction", "Conviction")]
    [InlineData("若不認罪，王大明跟李小文因詐欺罪，都被重判七年有期徒刑。", "", "")]
    [InlineData("王大明等候宣判後獲刑三年，罰金十萬元。", "Conviction|Fine", "")]
    [InlineData("王大明遭求刑三年，罰金十萬元。", "", "")]
    [InlineData("王大明未獲刑三年，罰金十萬元。", "", "")]
    [InlineData("王大明報案後，李小文因詐欺罪，都被重判七年有期徒刑。", "", "")]
    [InlineData("王大明出庭，跟副總李小文因詐欺罪，都被重判七年有期徒刑。", "", "")]
    [InlineData("王大明，跟副總李小文的妻子因詐欺罪，都被重判七年有期徒刑。", "", "")]
    [InlineData("王大明的妻子，跟李小文因詐欺罪，都被重判七年有期徒刑。", "", "")]
    [InlineData("王大明公司，跟李小文因詐欺罪，都被重判七年有期徒刑。", "", "")]
    [InlineData("律師王大明，跟李小文因詐欺罪，都被重判七年有期徒刑。", "", "")]
    [InlineData("王大明，跟李小文因詐欺罪，都未被重判七年有期徒刑。", "", "")]
    [InlineData("王大明，跟李小文因另案，都被重判七年有期徒刑。", "", "")]
    [InlineData("王大明，跟李小文因詐欺罪，其中一人被重判七年有期徒刑。", "", "")]
    public void A_shared_sentence_is_everyones_on_the_closed_list_and_a_bare_fine_is_the_only_convicted_persons(string news, string his, string theOthers) =>
        Assert.Equal((his, theOthers), (StepsOf(news, "王大明"), StepsOf(news, "李小文")));

    private static string StepsOf(string news, string profile) =>
        string.Join("|", NewsDigests.ReadDigest(new(news), [profile]).Events.Where(e => e.IsOfThePerson && e.Certainty == NewsCertainty.Stated).Select(e => e.Type));
}
