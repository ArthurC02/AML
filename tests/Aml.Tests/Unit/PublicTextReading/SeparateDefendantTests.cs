using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(EventOwners), typeof(OwnerForms))]
public class SeparateDefendantTests
{
    [Theory]
    [InlineData("被告人李小文犯诈骗罪，判处有期徒刑一年，罚金二万，被告人王大明犯盗窃罪，判处有期徒刑两年，罚金五万。", "Conviction 有期徒刑两年|Fine", "Conviction 有期徒刑一年|Fine")]
    [InlineData("被告人李小文犯詐欺罪，判處有期徒刑一年，罰金二萬，被告人王大明犯竊盜罪，判處有期徒刑兩年，罰金五萬。", "Conviction 有期徒刑兩年|Fine", "Conviction 有期徒刑一年|Fine")]
    [InlineData("被告人李小文犯詐欺罪，判處有期徒刑一年，併科罰金二萬元，被告人王大明犯竊盜罪，判處有期徒刑兩年，併科罰金五萬元。", "Conviction 有期徒刑兩年，併科罰金五萬元|Fine 五萬元", "Conviction 有期徒刑一年，併科罰金二萬元|Fine 二萬元")]
    [InlineData("被告人李小文犯詐欺罪，判處有期徒刑一年，被告人王大明無罪。", "", "Conviction 有期徒刑一年")]
    [InlineData("被告人李小文犯诈骗罪，判处有期徒刑一年，被告人王大明无罪。", "", "Conviction 有期徒刑一年")]
    [InlineData("法院判决被告人王大明、李小文犯非法经营罪，二被告人均被判处有期徒刑六个月，并处罚金五万元。", "Conviction 有期徒刑六个月，并处罚金五万元", "Conviction 有期徒刑六个月，并处罚金五万元")]
    [InlineData("法院判決被告人王大明、李小文犯非法經營罪，二被告人均被判處有期徒刑六個月，並處罰金五萬元。", "Conviction 有期徒刑六個月，並處罰金五萬元", "Conviction 有期徒刑六個月，並處罰金五萬元")]
    [InlineData("王大明、李小文夫婦均被判處有期徒刑六月。", "Conviction 有期徒刑六月", "Conviction 有期徒刑六月")]
    [InlineData("王大明、李小文夫妇均被判处有期徒刑六月。", "Conviction 有期徒刑六月", "Conviction 有期徒刑六月")]
    [InlineData("王大明、李小文母子二人均被判刑三年。", "Conviction 三年", "Conviction 三年")]
    [InlineData("王大明、李小文母親均被判刑三年。", "", "")]
    [InlineData("王大明、陳大同、李小文夫婦均被判刑三年。", "Conviction 三年", "")]
    [InlineData("被告王大明被判刑三年，被告當庭獲判無罪的李小文離開法院。", "Conviction 三年", "Acquittal")]
    [InlineData("被告李小文被判刑三年，被告王大明犯意明確。", "", "Conviction 三年")]
    [InlineData("檢方起訴被告李小文犯詐欺罪，被告王大明犯竊盜罪，兩人均否認。", "", "Indictment")]
    [InlineData("法院判決被告李小文犯詐欺罪，被告王大明犯竊盜罪，分別處有期徒刑一年、二年。", "", "")]
    [InlineData("法院一審判決，被告人李小文犯詐欺罪，被告人王大明犯竊盜罪，分別處有期徒刑一年、二年。", "", "")]
    [InlineData("檢察官建請法院判處被告李小文有期徒刑一年，被告王大明犯竊盜罪，判處有期徒刑二年。", "", "")]
    [InlineData("一審判處李小文有期徒刑三年，被告方主張無罪。", "", "Conviction 有期徒刑三年")]
    [InlineData("被告李小文犯詐欺罪，判處有期徒刑一年，被告陳大同犯侵占罪，判處有期徒刑三年，被告王大明犯竊盜罪，判處有期徒刑二年。", "Conviction 有期徒刑二年", "Conviction 有期徒刑一年")]
    [InlineData("被告人王大明犯詐欺罪，判處有期徒刑一年，被告人李小文犯竊盜罪，判處有期徒刑二年，均緩刑三年。", "Conviction 有期徒刑一年", "Conviction 有期徒刑二年，緩刑三年")]
    [InlineData("王大明、李小文夫婦其中一人被判刑。", "", "")]
    [InlineData("王大明、李小文夫妇其中一人被判刑。", "", "")]
    [InlineData("王大明與妻子到庭，另案李小文判刑三年。", "", "Conviction 三年")]
    [InlineData("王大明与妻子到庭，另案李小文判刑三年。", "", "Conviction 三年")]
    public void Each_defendant_of_a_sentence_has_their_own_ruling(string news, string his, string theOthers) =>
        Assert.Equal((his, theOthers), (Told(news, "王大明"), Told(news, "李小文")));

    [Theory]
    [InlineData("被告人林春樹犯詐欺罪，判處有期徒刑一年，罰金二萬，被告人王大明犯竊盜罪，判處有期徒刑兩年，罰金五萬。", "林春樹 Conviction|林春樹 Fine|王大明 Conviction|王大明 Fine")]
    [InlineData("被告人林春树犯诈骗罪，判处有期徒刑一年，罚金二万，被告人王大明犯盗窃罪，判处有期徒刑两年，罚金五万。", "林春树 Conviction|林春树 Fine|王大明 Conviction|王大明 Fine")]
    [InlineData("被告人林春樹的妻子犯詐欺罪，判處有期徒刑一年。", " Conviction")]
    [InlineData("林春樹犯詐欺罪，判處有期徒刑一年。", " Conviction")]
    [InlineData("被告林春共犯詐欺罪，判處有期徒刑一年。", " Conviction")]
    [InlineData("被告林春還犯詐欺罪，判處有期徒刑一年。", " Conviction")]
    [InlineData("被告林春妻犯詐欺罪，判處有期徒刑一年。", " Conviction")]
    [InlineData("被告林春樹犯案後畏罪潛逃，判處有期徒刑一年。", " Conviction")]
    [InlineData("被告林春樹企業社犯詐欺罪，判處罰金五萬元。", " Conviction| Fine")]
    public void A_named_defendant_with_an_offence_is_a_person_whatever_the_name_ends_on(string news, string expected) =>
        Assert.Equal(expected, string.Join("|", NewsDigests.ReadDigest(new(news), ["王大明"]).Events.Select(e => $"{e.Actor} {e.Type}")));

    private static string Told(string news, string profile) =>
        string.Join("|", NewsDigests.ReadDigest(new(news), [profile]).Events.Where(e => e.IsOfThePerson && e.Certainty == NewsCertainty.Stated)
            .Select(e => $"{e.Type} {e.Penalty ?? e.Amount}".TrimEnd()));
}
