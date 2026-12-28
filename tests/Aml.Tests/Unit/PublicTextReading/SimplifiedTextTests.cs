using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Rules;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest), typeof(NewsStated), typeof(DocumentReadings), typeof(AmlRelevanceStated), typeof(RulingText))]
public class SimplifiedTextTests
{
    private const string Simplified = "被告张文华（男，45岁）涉嫌诈欺，去年3月遭台北地检署起诉，不法所得300余万元。";
    private const string Mixed = "被告張文华（男，45歲）涉嫌诈欺，去年3月遭台北地检署起訴，不法所得300余萬元。";

    [Theory]
    [InlineData(Simplified, "张文华/男/45岁/诈欺/台北地检署/300余万元")]
    [InlineData(Mixed, "張文华/男/45歲/诈欺/台北地检署/300余萬元")]
    public void The_digest_reads_the_text_and_shows_it_as_written(string text, string shown)
    {
        var digest = NewsDigests.ReadDigest(new(text, new(2024, 5, 20)), ["張文華"]);
        var (person, indictment) = (Assert.Single(digest.People), Assert.Single(digest.Events));
        Assert.Equal((NewsMatch.ProfileName, NewsParty.Suspect, NewsEventType.Indictment, NewsCertainty.Stated, "2023-03"),
            (person.Match, person.Party, indictment.Type, indictment.Certainty, indictment.DateValue?.ToString()));
        Assert.Equal(shown, string.Join("/", person.Identifiers.Select(i => i.Text).Prepend(person.Name).Concat(indictment.Offences).Append(indictment.Agency).Append(indictment.Amount)));
        Assert.Equal((person.Name, text[..^1], "FRAUD"), (indictment.Actor, indictment.Quote, Assert.Single(indictment.OffenceCategories)));
    }

    [Theory]
    [InlineData("张文华（45岁）遭起诉。", "45", "")]
    [InlineData("张文华（民国68年3月5日生）遭起诉。", "", "1979-03-05")]
    [InlineData("張文华（68年次）遭起诉。", "", "1979")]
    [InlineData("张文华40几岁。", "40-49", "")]
    [InlineData("公开资料显示，张文华生于1956年8月，河北人。", "", "1956-08")]
    [InlineData("张文华出生于1956年8月3日。", "", "1956-08-03")]
    [InlineData("張文华，生於民國45年8月，臺北人。", "", "1956-08")]
    [InlineData("张文华，男，汉族，1969年11月生，大专学历。", "", "1969-11")]
    [InlineData("张文华，女，布依族，生于1969年11月，贵州人。", "", "1969-11")]
    [InlineData("张文华生于1956年8月的儿子也被调查。", "", "")]
    [InlineData("张文华生于1950年代。", "", "")]
    [InlineData("张文华生于1956年前后。", "", "")]
    [InlineData("张文华生于56年8月。", "", "")]
    [InlineData("张文华的妻子生于1956年8月。", "", "")]
    [InlineData("张文华、李小明生于1956年8月。", "", "")]
    public void The_values_stated_beside_a_name_are_read(string text, string ages, string born)
    {
        var stated = NewsStated.Read(text, ["張文華"]);
        Assert.Equal(ages, string.Join(",", stated.Ages.Select(a => a.Upper is { } upper && upper != a.Age ? $"{a.Age}-{upper}" : $"{a.Age}")));
        Assert.Equal(born, string.Join(",", stated.FullFormBirthDates.Select(NewsBirthDates.Parse)));
    }

    [Theory]
    [InlineData("由江苏省南京市中级人民法院判处被告人张文华死刑，缓期二年执行，剥夺政治权利终身，并处没收个人全部财产。", "Confiscation江苏省南京市中级人民法院|Conviction江苏省南京市中级人民法院死刑，缓期二年执行，剥夺政治权利终身，并处没收个人全部财产")]
    [InlineData("北京市第一中级人民法院判处被告人张文华有期徒刑十四年，并处罚金人民币四百万元。", "Conviction北京市第一中级人民法院有期徒刑十四年，并处罚金人民币四百万元|Fine北京市第一中级人民法院")]
    [InlineData("被告人张文华被判处死刑。", "Conviction死刑")]
    [InlineData("被告人张文华一审获刑十年。", "Conviction十年")]
    [InlineData("被告人张文华被判处死刑、缓期2年。", "Conviction死刑、缓期2年")]
    [InlineData("重庆市第五中级人民法院判处张文华拘役十日。", "Conviction重庆市第五中级人民法院拘役十日")]
    [InlineData("新疆维吾尔自治区高级人民法院判处张文华死刑。", "Conviction新疆维吾尔自治区高级人民法院死刑")]
    [InlineData("在内蒙古自治区呼和浩特市人民检察院，张文华被逮捕。", "Arrest内蒙古自治区呼和浩特市人民检察院")]
    [InlineData("北京市人民检察院第二分院逮捕张文华。", "Arrest北京市人民检察院第二分院")]
    [InlineData("张文华被深圳市公安局南山分局刑拘。", "Arrest深圳市公安局南山分局")]
    [InlineData("被告人张文华被武汉市公安局刑事拘留。", "Arrest武汉市公安局")]
    [InlineData("被告人张文华被行政拘留。", "")]
    [InlineData("被告人张文华被取保候审。", "Bail")]
    public void The_procedures_penalties_and_agencies_of_a_mainland_report_are_read(string text, string events) =>
        Assert.Equal(events, string.Join("|", NewsDigests.ReadDigest(new(text), ["張文華"]).Events.Select(e => $"{e.Type}{e.Agency}{e.Penalty}").Order(StringComparer.Ordinal)));

    [Theory]
    [InlineData("张文华一审获刑14年。", LegalStage.Convicted)]
    [InlineData("张文华获刑事后上诉。", LegalStage.Convicted)]
    [InlineData("張文華涉嫌詐欺，警方獲刑事局支援偵辦。", LegalStage.Alleged)]
    [InlineData("张文华涉嫌诈骗，警方获刑事警察局协助侦办。", LegalStage.Alleged)]
    [InlineData("张文华获不起诉处分。", LegalStage.Dismissed)]
    [InlineData("张文华提起诉愿。", LegalStage.Unknown)]
    [InlineData("监委对张文华立案审查调查，其涉嫌受贿问题移送检察机关依法审查起诉。", LegalStage.Alleged)]
    [InlineData("张文华案移送审查起诉。同年检察院对张文华提起公诉。", LegalStage.Indicted)]
    [InlineData("張文华遭判处有期徒刑三年。", LegalStage.Convicted)]
    [InlineData("被告 张文华\n上列被告因诈欺案件，本院判决如下：\n主 文\n张文华无罪。\n理 由\n略。", LegalStage.Acquitted)]
    [InlineData("本院113年度诉字第1号被告张文华诈欺案件，于今日宣判。\n一、主文\n张文华处有期徒刑1年。", LegalStage.Convicted)]
    public void The_stage_rules_read_reports_and_court_texts(string text, LegalStage stage) =>
        Assert.Equal(stage, LegalStageReading.FromNews(text, ["張文華"]).Stage);

    [Theory]
    [InlineData("张文华酒后驾车。", false, true)]
    [InlineData("张文华酒后驾车，另违反枪炮弹药刀械管制条例。", true, true)]
    [InlineData("张文华酒驾，另盗采砂石。", true, true)]
    [InlineData("张文华酒驾致人于死。", true, true)]
    public void Aml_relevance_reads_both_kinds_of_conduct(string text, bool predicate, bool other) =>
        Assert.Equal(new AmlRelevanceStated(false, predicate, other), AmlRelevanceStated.Read(text, ["張文華"]));

    [Fact]
    public void The_news_models_get_traditional_characters_and_their_answer_is_shown_as_written()
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "羈押", "Detention", .9f));
        var entity = Assert.Single(NewsModelReading.Read("张文华涉嫌诈欺。法院裁定羁押張文华。", ["張文華"], model).Entities);
        Assert.Contains(("張文華", "法院裁定羈押張文華。"), model.Asked);
        Assert.Equal(("张文华", "張文华", true, "法院裁定羁押張文华。"), (entity.Name, Assert.Single(entity.OtherForms), entity.ProfileName, Assert.Single(entity.Events).Quote));
    }

    [Fact]
    public void A_document_keeps_its_text_and_every_writing_of_a_person()
    {
        const string text = "被告张文华涉嫌诈欺。張文華遭起诉。";
        var found = DocumentReadings.Find(new(DocumentId.Of("https://example.test/a"), text), null);
        var person = Assert.Single(found.Read(found.News).Persons);
        Assert.Equal((text, text, "张文华", "张文华,張文華", LegalStage.Indicted),
            (found.Document.Text, found.News[0].Texts[0], person.Name, string.Join(",", person.Forms), person.Stage));
    }

    [Fact]
    public void A_quote_is_grounded_beside_the_name_in_either_script_and_only_as_written()
    {
        const string text = "法院裁定羁押张文华。";
        Assert.Equal((true, false), (QuoteGrounding.Grounded("裁定羁押", text, ["張文華"]), QuoteGrounding.Grounded("裁定羈押", text, ["張文華"])));
    }

    [Theory]
    [InlineData("法院裁定羈押鍾大明。天氣晴。天氣雨。天氣陰。", true)]
    [InlineData("法院裁定羈押鍾大明。天氣晴。天氣雨。天氣陰。鐘大明到庭旁聽。", false)]
    public void A_quote_beside_another_writing_is_not_grounded_where_the_text_holds_the_name_itself(string text, bool grounded) =>
        Assert.Equal(grounded, QuoteGrounding.Grounded("裁定羈押", text, ["鐘大明"]));
}
