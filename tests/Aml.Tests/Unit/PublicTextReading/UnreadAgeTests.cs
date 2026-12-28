using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Ages;
using static Aml.Tests.Unit.PublicTextReading.StatedAgeAsserts;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsStated), typeof(StatedAges), typeof(UnreadAges))]
public class UnreadAgeTests
{
    [Theory]
    [InlineData("王大同（45歲左右）與張文華涉嫌詐欺。")]
    [InlineData("王大同、李小明分別為44歲、45涉嫌詐欺，張文華否認。")]
    [InlineData("張文華等人分別為44歲、45歲。")]
    [InlineData("張文華25歲那年涉案。")]
    [InlineData("時年約 30 歲的張文華涉嫌詐欺。")]
    [InlineData("張文華時年約45歲涉嫌詐欺。")]
    [InlineData("Chang Wen-hua was in his 40s.")]
    [InlineData("Chang Wen-hua, aged 45 at the time, was indicted.")]
    public void An_age_left_unread_in_the_sentence_leaves_the_item_incomplete(string text) =>
        Assert.False(NewsStated.Read(text, ["張文華", "Chang Wen-hua"]).ReadsCompletely);

    [Theory]
    [InlineData("張文華", "張文華30歲時的照片昨日曝光。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時左右離職。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時至35歲間擔任董事。", "30@event,35?", false)]
    [InlineData("張文華", "時年30歲的張文華（45歲左右）涉嫌詐欺。", "30@event,45?", false)]
    [InlineData("張文華", "時年30歲及40歲的張文華涉嫌詐欺。", "40?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲或45歲時涉嫌詐欺。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，時年45歲或25歲。", "25?", false)]
    [InlineData("張文華", "張文華30歲時以上述手法涉嫌詐欺。", "30@event", true)]
    [InlineData("張文華", "張文華，時年20歲，現45歲左右。", "20@event,45?", false)]
    public void An_age_at_the_event_is_read_as_such_and_drops_only_its_own_number(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "李四（45歲）、張文華（30歲）涉嫌詐欺。", "30,45?", false)]
    [InlineData("張文華", "張文華，45歲、30歲左右。", "45,30?", false)]
    [InlineData("張文華", "30歲的張文華（40至50歲）涉嫌詐欺。", "30,40?,50?", false)]
    [InlineData("Chang Wen-hua", "30-year-old Chang Wen-hua, aged 40 to 50, was indicted.", "30,40?,50?", false)]
    [InlineData("張文華", "30歲的張文華（45歲左右）涉嫌詐欺。", "30,45?", false)]
    public void A_closed_age_and_an_unread_one_beside_it_are_both_read(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("阮彥澄", "阮彥澄，25歲到2025年仍未歸案。", "25?")]
    [InlineData("張文華", "張文華45歲到案說明。", "45?")]
    [InlineData("張文華", "張文華，45歲－退休教師。", "45?")]
    [InlineData("張文華", "張文華，45歲的他涉嫌詐欺。", "45?")]
    [InlineData("張文華", "張文華，3歲女兒走失。", "3?")]
    [InlineData("張文華", "張文華，45歲以上。", "45?")]
    [InlineData("張文華", "張文華，30歲的被告李四否認犯行。", "30?")]
    [InlineData("張文華", "被告（45歲）張文華涉嫌詐欺。", "45?")]
    public void An_age_after_the_name_without_a_terminator_is_an_uncertain_age(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData("張文華", "張文華（約45歲）涉嫌詐欺。", "45?")]
    [InlineData("張文華", "張文華，不到30歲即涉嫌詐欺。", "30?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged about 45, was indicted.", "45?")]
    [InlineData("張文華", "檢方指出，45歲左右的張文華涉嫌詐欺。", "45?")]
    [InlineData("張文華", "45歲左右，張文華涉嫌詐欺。", "45?")]
    [InlineData("阮彥澄", "最多38歲的阮彥澄涉嫌詐欺。", "38?")]
    [InlineData("阮彥澄", "其餘38歲的阮彥澄涉嫌詐欺。", "38?")]
    [InlineData("張文華", "張文華（男，約45歲）涉嫌詐欺。", "45?")]
    [InlineData("弗拉基米爾", "弗拉基米爾（45歲左右）涉嫌詐欺。", "45?")]
    [InlineData("阮彥澄", "阮彥澄（約25歲）與王大同分別判處有期徒刑。", "25?")]
    public void An_approximation_or_threshold_of_one_number_is_that_number_uncertain(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData("阮彥澄", "警方找不到25歲的阮彥澄。", "25?")]
    [InlineData("張文華", ">30歲的張文華涉嫌詐欺。", "30?")]
    [InlineData("張文華", "＋30歲的張文華涉嫌詐欺。", "30?")]
    [InlineData("Chang Wen-hua", "roughly 30-year-old Chang Wen-hua was indicted.", "30?")]
    [InlineData("Chang Wen-hua", "approx. 30-year-old Chang Wen-hua was indicted.", "30?")]
    [InlineData("Chang Wen-hua", "over-30-year-old Chang Wen-hua was indicted.", "30?")]
    [InlineData("Chang Wen-hua", ">30-year-old Chang Wen-hua was indicted.", "30?")]
    public void A_number_before_the_name_that_starts_no_clause_is_an_uncertain_age(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData("李四", "李四 60歲左右。", "60?", false)]
    [InlineData("張三", "張三、25歲左右。", "25?", false)]
    [InlineData("張文1", "張文1 60歲左右。", "60?", false)]
    [InlineData("張正一", "張正一，45歲，涉嫌詐欺。", "45", true)]
    [InlineData("林文九", "林文九，四十五歲，涉嫌詐欺。", "45", true)]
    [InlineData("張文1", "張文1，45歲，涉嫌詐欺。", "45", true)]
    [InlineData("林百", "林百 25歲左右。", "25?", false)]
    [InlineData("張正一", "張正一 45歲", "45", true)]
    [InlineData("林文九", "林文九, 45 years old, was indicted.", "45", true)]
    public void A_number_written_in_the_name_is_no_part_of_the_age(string name, string text, string ages, bool complete) =>
        AgesAre(name, text, ages, complete);

    [Theory]
    [InlineData("張文華", "張文華，40多歲。", "40-49?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, in his 40s, was indicted.", "40-49?")]
    [InlineData("Chang Wen-hua", "In his 40s, Chang Wen-hua was indicted.", "40-49?")]
    [InlineData("阮彥澄", "阮彥澄，25歲多次涉嫌詐欺。", "25?")]
    [InlineData("阮彥澄", "60+歲的阮彥澄涉嫌詐欺。", "60-69?")]
    [InlineData("阮彥澄", "阮彥澄（60＋歲）涉嫌詐欺。", "60-69?")]
    [InlineData("張文華", "張文華，數十歲。", "10?")]
    [InlineData("張文華", "張文華，十幾歲。", "10-19?")]
    [InlineData("張文華", "張文華，十數歲。", "10-19?")]
    [InlineData("張文華", "張文華，40餘歲。", "40-49?")]
    [InlineData("張文華", "張文華，40余歲。", "40-49?")]
    [InlineData("張文華", "張文華，約五多歲。", "5-14?")]
    [InlineData("阮彥澄", "阮彥澄等人全數十八歲。", "18?")]
    [InlineData("張文華", "張文華，115多歲。", "115-120?")]
    [InlineData("張文華", "張文華，120多歲。", "120?")]
    [InlineData("張文華", "張文華（男，幾十歲）涉嫌詐欺。", "10?")]
    [InlineData("張文華", "警方調查，40多歲的張文華涉嫌詐欺。", "40-49?")]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、60+歲。", "25?,60-69?")]
    [InlineData("阮彥澄", "全數十八歲的阮彥澄等人涉嫌詐欺。", "18?")]
    public void A_vague_word_or_a_plus_directly_after_the_number_widens_it(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);

    [Theory]
    [InlineData("張文華", "張文華，二十五六歲。", "")]
    [InlineData("張文華", "王大同、張文華分別為44歲、五六十歲。", "44?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3٥, was found.", "")]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、150歲。", "25?")]
    [InlineData("阮彥澄", "阮彥澄，25歲及0歲。", "25?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3.5, was found.", "3?")]
    [InlineData("張文華", "2.5歲的張文華被發現。", "2?")]
    [InlineData("張文華", "五六十歲的張文華涉嫌詐欺。", "")]
    [InlineData("張文華", "王大同、張文華分別為七八十歲、45歲。", "45?")]
    [InlineData("Chang Wen-hua", "٥3-year-old Chang Wen-hua was found.", "")]
    [InlineData("阮彥澄", "阮彥澄，25歲或五六十歲。", "25?")]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 150 or 25, was indicted.", "25?")]
    public void A_number_that_does_not_parse_or_is_no_age_drops_only_itself_and_a_fraction_only_its_decimals(string name, string text, string ages) =>
        AgesAre(name, text, ages, complete: false);
}
