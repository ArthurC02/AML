using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Identifiers;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The stated reading: what one item's text states next to the Profile's names, read from the text and the names alone
/// (identity-adjudication.md#age-stated-in-a-source, #birth-date-and-gender-stated-in-a-source,
/// #implausible-age-at-a-dated-document-advisory). Invented text.
/// </summary>
[Unit(typeof(NewsStated))]
public class NewsStatedTests
{
    private static string Identifiers(IEnumerable<NewsIdentifier> found) => string.Join("|", found.Select(i => $"{i.Kind}:{i.Text ?? i.Number}"));

    [Fact]
    public void A_birth_date_and_a_gender_next_to_a_full_name_are_read_in_both_variants_with_the_role_before_it()
    {
        var r = NewsStated.Read("被告張文華（男，民國69年5月20日生）涉嫌詐欺。", ["張文華"]);

        Assert.Equal("Gender:男|BirthDate:民國69年5月20日生", Identifiers(r.Identifiers));
        Assert.True(r.ReadsCompletely);
        Assert.Equal(["民國69年5月20日生"], r.FullFormBirthDates);
        Assert.Empty(r.Ages);
        Assert.Empty(r.FullFormAges);
        Assert.Equal(0, r.InvalidAges);
        Assert.Equal("被告", r.ChildRole);
    }

    [Fact]
    public void An_age_with_時年_is_the_age_at_the_event()
    {
        var r = NewsStated.Read("張文華時年45歲時涉嫌詐欺。", ["張文華"]);

        Assert.Equal([new StatedAge(45, StatedAtEventTime: true, Uncertain: false)], r.Ages);
        Assert.Equal([new StatedAge(45, StatedAtEventTime: true, Uncertain: false)], r.FullFormAges);
        Assert.Equal(0, r.InvalidAges);
        Assert.Null(r.ChildRole);
    }

    [Fact]
    public void An_age_next_to_a_two_character_alias_inside_another_name_is_uncertain_and_no_full_form_value()
    {
        var r = NewsStated.Read("林文華（30歲）涉嫌詐欺。", ["張文華", "文華"]);

        Assert.Equal([new StatedAge(30, StatedAtEventTime: false, Uncertain: true)], r.Ages);
        Assert.Empty(r.FullFormAges);
        Assert.Empty(r.FullFormBirthDates);
        Assert.Null(r.ChildRole);
    }

    [Fact]
    public void A_text_without_the_name_gives_an_empty_complete_reading()
    {
        var r = NewsStated.Read("李大同（50歲，民國65年生）涉嫌詐欺。", ["張文華"]);

        Assert.Equal((0, true, 0, 0, 0, 0, (string?)null),
            (r.Identifiers.Count, r.ReadsCompletely, r.Ages.Count, r.InvalidAges, r.FullFormBirthDates.Count, r.FullFormAges.Count, r.ChildRole));
    }

    // identity-rules.md#two-year-conflict-on-stated-values: an age the text states next to a Profile name form and the
    // reader does not read leaves the item not read completely; an age it reads, or one of another noun or name, does not.
    [Theory]
    [InlineData("張文華（45歲左右）涉嫌詐欺。", false)]
    [InlineData("張文華（45歲上下）涉嫌詐欺。", false)]
    [InlineData("張文華（45歲以上）涉嫌詐欺。", false)]
    [InlineData("張文華（45歲以下）涉嫌詐欺。", false)]
    [InlineData("張文華（45歲出頭）涉嫌詐欺。", false)]
    [InlineData("張文華（45歲許）涉嫌詐欺。", false)]
    [InlineData("張文華（四十多歲）涉嫌詐欺。", false)]
    [InlineData("張文華（30至40歲）涉嫌詐欺。", false)]
    [InlineData("張文華（30歲至40歲）涉嫌詐欺。", false)]
    [InlineData("張文華45歲至50，涉嫌詐欺。", false)]
    [InlineData("張文華45歲到50歲涉嫌詐欺。", false)]
    [InlineData("張文華45歲～50，涉嫌詐欺。", false)]
    [InlineData("張文華（約45歲）涉嫌詐欺。", false)]
    [InlineData("約45歲的張文華涉嫌詐欺。", false)]
    [InlineData("不到30歲的張文華涉嫌詐欺。", false)]
    [InlineData("30至40歲的張文華涉嫌詐欺。", false)]
    [InlineData("45歲左右的張文華涉嫌詐欺。", false)]
    [InlineData("Chang Wen-hua, aged 30 months, was named.", false)]
    [InlineData("Chang Wen-hua, aged 3 weeks, was named.", false)]
    [InlineData("Chang Wen-hua, aged 30 to 40, was indicted.", false)]
    [InlineData("Chang Wen-hua, aged 30-40, was indicted.", false)]
    [InlineData("王大同、張文華分別為44歲、45涉嫌詐欺。", false)]
    // Any age-like expression next to the name that no form reads there (handoff 535, findings 2, 3, 5 to 8).
    [InlineData("30歲至40歲的張文華涉嫌詐欺。", false)]
    [InlineData("30歲到40歲的張文華涉嫌詐欺。", false)]
    [InlineData("30歲～40歲的張文華涉嫌詐欺。", false)]
    [InlineData("30歲-40歲的張文華涉嫌詐欺。", false)]
    [InlineData("不到 30 歲的張文華已移居海外。", false)]
    [InlineData("約 30 歲的張文華涉嫌詐欺。", false)]
    [InlineData("未滿 18 歲的張文華曾涉案。", false)]
    [InlineData("王大同、張文華分別為44歲、30歲至40歲。", false)]
    [InlineData("王大同、張文華分別為44歲、30歲左右。", false)]
    [InlineData("王大同、張文華分別為44歲、30歲時涉案。", false)]
    [InlineData("王大同、張文華分別為44歲、30歲的兒子。", false)]
    [InlineData("張文華、王大同分別為45歲左右、50歲。", false)]
    [InlineData("王大同、張文華分別為44歲、約45歲。", false)]
    [InlineData("30–40歲的張文華涉嫌詐欺。", false)]
    [InlineData("張文華30歲–40歲涉嫌詐欺。", false)]
    [InlineData("張文華（30–40歲）涉嫌詐欺。", false)]
    [InlineData("30-40-year-old Chang Wen-hua was indicted.", false)]
    [InlineData("30 to 40-year-old Chang Wen-hua was indicted.", false)]
    [InlineData("Chang Wen-hua, 30 to 40 years old, was indicted.", false)]
    [InlineData("Chang Wen-hua, 30 months old, was named.", false)]
    [InlineData("張文華（40幾歲）涉嫌詐欺。", false)]
    [InlineData("四十幾歲的張文華涉嫌詐欺。", false)]
    [InlineData("張文華（約40多歲）涉嫌詐欺。", false)]
    [InlineData("張文華（約30至40歲）涉嫌詐欺。", false)]
    [InlineData("張文華（年約45歲）涉嫌詐欺。", false)]
    [InlineData("張文華（年近45歲）涉嫌詐欺。", false)]
    [InlineData("時年約 30 歲的張文華涉嫌詐欺。", false)]
    [InlineData("時年不到 30 歲的張文華涉嫌詐欺。", false)]
    [InlineData("張文華（45歲）涉嫌詐欺。", true)]
    [InlineData("張文華，30歲的王大同涉嫌詐欺。", false)] // 的 and a word that is no same-person word: unread
    [InlineData("張文華45歲時涉嫌詐欺。", true)]
    [InlineData("張文華時年約45歲涉嫌詐欺。", false)]
    [InlineData("王大同（45歲左右）與張文華涉嫌詐欺。", false)]
    [InlineData("王大同、李小明分別為44歲、45涉嫌詐欺，張文華否認。", false)] // 分別, an age marker and the name, no list read for it
    // The closed design (an age is read only in a closed form; any other age-like expression next to the name is unread).
    [InlineData("張文華，3歲女兒走失。", false)]
    [InlineData("張文華，25歲妻子遇害。", false)]
    [InlineData("張文華，45歲前後。", false)]
    [InlineData("張文華，40歲開外。", false)]
    [InlineData("張文華，45歲及以上。", false)]
    [InlineData("快45歲的張文華涉嫌詐欺。", false)]
    [InlineData("平均45歲的張文華涉嫌詐欺。", false)]
    [InlineData("45歲或50歲的張文華涉嫌詐欺。", false)]
    [InlineData("張文華25歲那年涉案。", false)]
    [InlineData("張文華25歲前涉案。", false)]
    [InlineData("張文華25歲起涉案。", false)]
    [InlineData("張文華25歲之後涉案。", false)]
    [InlineData("張文華25歲生日當天涉案。", false)]
    [InlineData("Chang Wen-hua, aged 45 at the time, was indicted.", false)]
    [InlineData("Chang Wen-hua, aged 45+, was indicted.", false)]
    [InlineData("Chang Wen-hua, aged 45 or 46, was indicted.", false)]
    [InlineData("about 45-year-old Chang Wen-hua was indicted.", false)]
    [InlineData("Chang Wen-hua, aged 3 days, was named.", false)]
    [InlineData("Chang Wen-hua, aged over 45, was indicted.", false)]
    [InlineData("Chang Wen-hua was in his 40s.", false)]
    [InlineData("張文華、王大同，分別為44歲、45歲。", false)]
    [InlineData("張文華等人分別為44歲、45歲。", false)]
    [InlineData("張文華，40和50歲。", false)]
    [InlineData("張文華，年紀約45歲。", false)]
    [InlineData("張文華，二十五六歲。", false)]
    [InlineData("張文華，45歲、30歲左右。", false)]
    [InlineData("45歲前後的張文華涉嫌詐欺。", false)]
    [InlineData("李四（45歲）、張文華（30歲）涉嫌詐欺。", false)]
    [InlineData("張文華（30歲）與李四（45歲）涉嫌詐欺。", false)]
    [InlineData("張文華，45歲的他涉嫌詐欺。", false)]
    [InlineData("張文華，45歲的被告否認。", false)]
    [InlineData("張文華，45歲的男子涉嫌詐欺。", false)]
    [InlineData("張文華，45歲的張男涉嫌詐欺。", false)]
    public void An_unread_age_next_to_a_name_form_leaves_the_item_not_read_completely(string text, bool complete) =>
        Assert.Equal(complete, NewsStated.Read(text, ["張文華", "Chang Wen-hua"]).ReadsCompletely);

    // Name, text → the ages read (low-high? an uncertain span) and whether the item reads completely. An age outside the closed
    // forms near a name is a span of the numbers before its unit, read with no grammar; a numeral that does not parse gives
    // none (extraction-and-normalization.md#ages-in-source-text).
    [Theory]
    [InlineData("張文華", "張文華30歲時的照片昨日曝光。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時以上述手法涉嫌詐欺。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時以下列帳戶洗錢。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時左右離職。", "30@event", true)]
    [InlineData("張文華", "張文華30歲時至35歲間擔任董事。", "30@event,35?", false)]
    [InlineData("阮彥澄", "一、25歲的阮彥澄涉嫌詐欺。", "1?,25?", false)]
    [InlineData("阮彥澄", "1、25歲的阮彥澄涉嫌詐欺。", "1?,25?", false)]
    [InlineData("阮彥澄", "警方找不到25歲的阮彥澄。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲到2025年仍未歸案。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲到一審判決前均否認。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲到三重分局應訊。", "25?", false)]
    [InlineData("張文華", "張文華45歲到案說明。", "45?", false)]
    [InlineData("張文華", "張文華，45歲到案後否認。", "45?", false)]
    [InlineData("張文華", "張文華，45歲至案發時未婚。", "45?", false)]
    [InlineData("張文華", "張文華，45歲到職。", "45?", false)]
    [InlineData("張文華", "張文華，45歲－退休教師。", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 - a retired teacher", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 45 to the court's surprise", "45?", false)]
    [InlineData("張文華", "張文華，45歲的他涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "張文華，45歲的張男涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "李四（45歲）、張文華（30歲）涉嫌詐欺。", "30,45?", false)]
    [InlineData("張文華", "張文華（30歲）與李四（45歲）涉嫌詐欺。", "30,45?", false)]
    [InlineData("張文華", "張文華，45歲、30歲左右。", "45,30?", false)]
    [InlineData("張文華", "張文華，3歲女兒走失。", "3?", false)]
    [InlineData("張文華", "張文華（約45歲）涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "張文華，不到30歲即涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", "張文華，45歲前後。", "45?", false)]
    [InlineData("張文華", "張文華，45歲以上。", "45?", false)]
    [InlineData("張文華", "張文華，快45歲了。", "45?", false)]
    [InlineData("張文華", "張文華，30至40歲。", "30?,40?", false)]
    [InlineData("張文華", "張文華，40和50歲之間。", "40?,50?", false)]
    [InlineData("張文華", "張文華，45歲或50歲。", "45?,50?", false)]
    [InlineData("張文華", "張文華，二十五六歲。", "", false)]
    [InlineData("張文華", "張文華，40多歲。", "40-49?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, in his 40s, was indicted.", "40-49?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3 months, was found.", "3?", false)]
    [InlineData("張文華", "30歲的張文華（45歲左右）涉嫌詐欺。", "30,45?", false)]
    [InlineData("張文華", "30歲的張文華（約45歲）涉嫌詐欺。", "30,45?", false)]
    [InlineData("張文華", "30歲的張文華（40至50歲）涉嫌詐欺。", "30,40?,50?", false)]
    [InlineData("張文華", "時年30歲的張文華（45歲左右）涉嫌詐欺。", "30@event,45?", false)]
    [InlineData("Chang Wen-hua", "30-year-old Chang Wen-hua, aged 40 to 50, was indicted.", "30,40?,50?", false)]
    [InlineData("張文華", "張文華30歲至40足歲涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "張文華30歲至40之間。", "30?", false)]
    [InlineData("張文華", "張文華30歲至40間。", "30?", false)]
    [InlineData("張文華", "張文華30歲至40左右。", "30?", false)]
    [InlineData("張文華", "張文華30歲至40涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", "張文華30歲～40涉嫌詐欺。", "30?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲到案說明。", "25?,44?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲到職。", "25?,44?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲至案發時未婚。", "25?,44?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲－退休教師。", "25?,44?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲至30歲。", "25?,30?,44?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲多次涉嫌詐欺。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲幾度涉嫌詐欺。", "25?", false)]
    [InlineData("張文華", "張文華（五六十歲）涉嫌詐欺。", "", false)]
    [InlineData("張文華", "五六十歲的張文華涉嫌詐欺。", "", false)]
    [InlineData("張文華", "張文華（七八十歲）涉嫌詐欺。", "", false)]
    [InlineData("張文華", "王大同、張文華分別為44歲、五六十歲。", "44?", false)]
    [InlineData("張文華", "王大同、張文華分別為七八十歲、45歲。", "45?", false)]
    [InlineData("Chang Wen-hua", "30-to-40-year-old Chang Wen-hua was indicted.", "30?,40?", false)]
    [InlineData("Chang Wen-hua", "30 - 40-year-old Chang Wen-hua was indicted.", "30?,40?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged about 45, was indicted.", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged over 45, was indicted.", "45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged under 45, was indicted.", "45?", false)]
    [InlineData("張文華", "張文華、王大同分別為年滿 30 至 40 歲、50歲。", "30?,40?", false)]
    [InlineData("張文華", "張文華、王大同分別為超過三十五至四十歲、50歲。", "35?,40?", false)]
    // handoff 535 third pass.
    [InlineData("張文華", "張文華（男，約45歲）涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "張文華（男，不到30歲）涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", "張文華（男，現年約45歲）涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "張文華（男，幾十歲）涉嫌詐欺。", "10?", false)]
    [InlineData("張文華", "張文華（男， 40多歲）涉嫌詐欺。", "40-49?", false)]
    [InlineData("張文華", "張文華，男，約45歲。", "45?", false)]
    [InlineData("張文華", "張文華，30歲、約45歲。", "30,45?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, male, aged 40 to 50, was indicted.", "40?,50?", false)]
    [InlineData("張文華", "檢方指出，45歲左右的張文華涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "警方調查，40多歲的張文華涉嫌詐欺。", "40-49?", false)]
    [InlineData("張文華", "日前，45歲前後的張文華涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "經查，五六十歲的張文華涉嫌詐欺。", "", false)]
    [InlineData("張文華", "張文華（男性，45歲左右）涉嫌詐欺。", "45?", false)]
    [InlineData("弗拉基米爾", "弗拉基米爾（45歲左右）涉嫌詐欺。", "45?", false)]
    [InlineData("弗拉基米爾", "弗拉基米爾（40多歲）涉嫌詐欺。", "40-49?", false)]
    [InlineData("張文華", "45歲左右，張文華涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "45歲前後，張文華涉嫌詐欺。", "45?", false)]
    [InlineData("張文華", "40和50歲之間，張文華涉嫌詐欺。", "40?,50?", false)]
    [InlineData("Chang Wen-hua", "In his 40s, Chang Wen-hua was indicted.", "40-49?", false)]
    [InlineData("Chang Wen-hua", "30 to 40 years old, Chang Wen-hua was indicted.", "30?,40?", false)]
    [InlineData("Chang Wen-hua", "Aged 3 months, Chang Wen-hua was found.", "3?", false)]
    [InlineData("Chang Wen-hua", "Aged 45+, Chang Wen-hua was indicted.", "45?", false)]
    [InlineData("張文華", "張文華、王大同分別為30歲、44歲，張文華（45歲左右）否認犯行。", "45?,44?,30?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲到案說明，檢方分別偵結起訴。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄（約25歲）與王大同分別判處有期徒刑。", "25?", false)]
    [InlineData("張文華", "張文華，30歲的被告李四否認犯行。", "30?", false)]
    [InlineData("張文華", "張文華，30歲的女性友人到場作證。", "30?", false)]
    [InlineData("張文華", "張文華，30歲的男子王大同為其共犯。", "30?", false)]
    [InlineData("張文華", "張文華，30歲的他人帳戶遭凍結。", "30?", false)]
    [InlineData("張文華", "30、40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "30及40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "30/40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "30〜40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "三、四十歲的張文華涉嫌詐欺。", "3?,40?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲到2025年仍未歸案。", "25?,44?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲到一審判決前均否認。", "25?,44?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲到三重分局應訊。", "25?,44?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3.5 months, was found.", "3?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 3٥, was found.", "", false)]
    [InlineData("Chang Wen-hua", "٥3-year-old Chang Wen-hua was found.", "", false)]
    // Fourth pass.
    [InlineData("張文華", "2.5歲的張文華被發現。", "2?", false)]
    [InlineData("Chang Wen-hua", "2.5-year-old Chang Wen-hua was found.", "2?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 2.5 y/o, was found.", "2?", false)]
    [InlineData("張文華", "時年30歲及40歲的張文華涉嫌詐欺。", "40?", false)]
    [InlineData("張文華", "30歲及40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("阮彥澄", "阮彥澄（男）與王大同分別為25歲、44歲。", "25?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為44歲、25歲，時任公司董事。", "25?,44?", false)]
    [InlineData("阮彥澄", "一、二十五歲的阮彥澄涉嫌詐欺。", "1?,25?", false)]
    [InlineData("阮彥澄", "10、25歲的阮彥澄涉嫌詐欺。", "10?,25?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age about 45, was indicted.", "45?", false)]
    [InlineData("Chang Wen-hua", "In their 40s, the suspect Chang Wen-hua was indicted.", "40-49?", false)]
    [InlineData("張文華", "張文華，時年20歲，現45歲左右。", "20@event,45?", false)]
    [InlineData("張文華", "被告（45歲）張文華涉嫌詐欺。", "45?", false)]
    // Fifth pass: a span is never wider than its expression; any symbol before an age before the name leaves it unread.
    [InlineData("李四", "李四 60歲左右。", "60?", false)]
    [InlineData("李四", "李四60歲到案說明。", "60?", false)]
    [InlineData("林百", "林百 25歲左右。", "25?", false)]
    [InlineData("張三", "張三、25歲左右。", "25?", false)]
    [InlineData("張文1", "張文1 60歲左右。", "60?", false)]
    [InlineData("阮彥澄", "一、60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "1、60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "一、六十歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "10、60歲的阮彥澄涉嫌詐欺。", "10?,60?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為20、60歲。", "20?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age 60, was arrested on 20 May 2026.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged about 60, died 20 May.", "60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged over 25, faces 50 counts.", "25?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged about 25, stole $50 million.", "25?", false)]
    [InlineData("Chang Wen-hua", "On May 20, Chang Wen-hua (60 years old) was indicted.", "60?", false)]
    [InlineData("Chang Wen-hua", "On May 20, Chang Wen-hua, 60 y/o, was indicted.", "60?", false)]
    [InlineData("張文華", "＞30歲的張文華涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", ">30歲的張文華涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", "≥30歲的張文華涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", "<60歲的張文華涉嫌詐欺。", "60?", false)]
    [InlineData("張文華", "≈30歲的張文華涉嫌詐欺。", "30?", false)]
    [InlineData("張文華", "＋30歲的張文華涉嫌詐欺。", "30?", false)]
    [InlineData("Chang Wen-hua", ">30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "~30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "roughly 30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "approx. 30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "more than 30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "over-30-year-old Chang Wen-hua was indicted.", "30?", false)]
    [InlineData("Chang Wen-hua", "30 / 40-year-old Chang Wen-hua was indicted.", "30?,40?", false)]
    [InlineData("Chang Wen-hua", "30〜40-year-old Chang Wen-hua was indicted.", "30?,40?", false)]
    // Sixth pass: every number is its own age, a range's two included.
    [InlineData("阮彥澄", "1. 60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "2. 60歲的阮彥澄涉嫌詐欺。", "2?,60?", false)]
    [InlineData("阮彥澄", "10. 60歲的阮彥澄涉嫌詐欺。", "10?,60?", false)]
    [InlineData("阮彥澄", "1． 60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "1 60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "阮彥澄，114.05.20 25歲左右。", "114?,25?", false)]
    [InlineData("阮彥澄", "阮彥澄，114-05-20 25歲左右。", "114?,5?,20?,25?", false)]
    [InlineData("阮彥澄", "阮彥澄，2025-05-20 60歲左右。", "5?,20?,60?", false)]
    [InlineData("阮彥澄", "2026-03-01 — 60歲的阮彥澄涉嫌詐欺。", "3?,1?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua and John Smith, aged 20 and 60 respectively.", "20?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 20 or 60, was indicted.", "20?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 20/60, was indicted.", "20?,60?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 20 or 60 years old, was indicted.", "20?,60?", false)]
    [InlineData("Chang Wen-hua", "20/60-year-old Chang Wen-hua was indicted.", "20?,60?", false)]
    [InlineData("Chang Wen-hua", "2026-03-01 — 60-year-old Chang Wen-hua was indicted.", "3?,1?,60?", false)]
    [InlineData("張文華", "30至40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "30歲至40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("張文華", "30-40歲的張文華涉嫌詐欺。", "30?,40?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 40 to 50, was indicted.", "40?,50?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 40-50 years old, was indicted.", "40?,50?", false)]
    // Seventh pass: no two numbers join; a number that does not parse drops only itself; 60+歲 is vague; 最多38歲 is 38.
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、五六十歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25或五六十歲。", "25?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、150歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲或五六十歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲及五六十歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲至五六十歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲及150歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲及0歲。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄（60+歲）涉嫌詐欺。", "60-69?", false)]
    [InlineData("阮彥澄", "60+歲的阮彥澄涉嫌詐欺。", "60-69?", false)]
    [InlineData("阮彥澄", "阮彥澄，60+歲。", "60-69?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、60+歲。", "25?,60-69?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲及60+歲。", "25?,60-69?", false)]
    [InlineData("阮彥澄", "114 — 25歲的阮彥澄涉嫌詐欺。", "114?,25?", false)]
    [InlineData("阮彥澄", "第100-25歲的阮彥澄涉嫌詐欺。", "100?,25?", false)]
    [InlineData("阮彥澄", "案號80 — 25歲的阮彥澄涉嫌詐欺。", "80?,25?", false)]
    [InlineData("阮彥澄", "1 — 60歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "2 — 60歲的阮彥澄涉嫌詐欺。", "2?,60?", false)]
    [InlineData("阮彥澄", "一 — 六十歲的阮彥澄涉嫌詐欺。", "1?,60?", false)]
    [InlineData("阮彥澄", "阮彥澄（最多38歲）涉嫌詐欺。", "38?", false)]
    [InlineData("阮彥澄", "阮彥澄，最多34歲。", "34?", false)]
    [InlineData("阮彥澄", "阮彥澄（至多38歲）涉嫌詐欺。", "38?", false)]
    [InlineData("阮彥澄", "阮彥澄，至多35歲。", "35?", false)]
    [InlineData("阮彥澄", "最多38歲的阮彥澄涉嫌詐欺。", "38?", false)]
    [InlineData("阮彥澄", "其餘38歲的阮彥澄涉嫌詐欺。", "38?", false)]
    [InlineData("阮彥澄", "多數38歲的阮彥澄涉嫌詐欺。", "38?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 25 or 150 years old, was indicted.", "25?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, 25/150 years old, was indicted.", "25?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 150 or 25, was indicted.", "25?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua and his son, aged 0 and 25, were named.", "25?", false)]
    [InlineData("Chang Wen-hua", "The court sentenced Chang Wen-hua, aged 60 to 10 years in prison.", "60?,10?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60 — 2 counts of fraud.", "60?,2?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, aged 60 - 10 years in prison.", "60?,10?", false)]
    [InlineData("Chang Wen-hua", "Chang Wen-hua, age 60 — 5 million in bribes.", "60?,5?", false)]
    [InlineData("Chang Wen-hua", "May 1 — 60-year-old Chang Wen-hua was indicted.", "1?,60?", false)]
    [InlineData("Chang Wen-hua", "On March 1 — 60-year-old Chang Wen-hua was indicted.", "1?,60?", false)]
    [InlineData("Chang Wen-hua", "No. 1 — 60-year-old Chang Wen-hua was indicted.", "1?,60?", false)]
    [InlineData("Chang Wen-hua", "May 1, '26 — 60-year-old Chang Wen-hua was indicted.", "26?,60?", false)]
    [InlineData("張文華", "張文華，數十歲。", "10?", false)]
    [InlineData("張文華", "張文華，十幾歲。", "10-19?", false)]
    [InlineData("張文華", "張文華，十數歲。", "10-19?", false)]
    [InlineData("張文華", "張文華，四十幾歲。", "40-49?", false)]
    [InlineData("張文華", "張文華，40餘歲。", "40-49?", false)]
    [InlineData("張文華", "張文華，40余歲。", "40-49?", false)]
    [InlineData("阮彥澄", "阮彥澄，25歲或45歲時涉嫌詐欺。", "25?", false)]
    [InlineData("阮彥澄", "阮彥澄，時年45歲或25歲。", "25?", false)]
    // Eighth pass: nothing before a number widens it; a fullwidth plus before the unit is a plus.
    [InlineData("阮彥澄", "阮彥澄等人全數十八歲。", "18?", false)]
    [InlineData("阮彥澄", "阮彥澄等人全數十四歲。", "14?", false)]
    [InlineData("阮彥澄", "被告阮彥澄等人多數十八歲。", "18?", false)]
    [InlineData("阮彥澄", "阮彥澄等半數十八歲。", "18?", false)]
    [InlineData("阮彥澄", "全數十八歲的阮彥澄等人涉嫌詐欺。", "18?", false)]
    [InlineData("阮彥澄", "阮彥澄（60＋歲）涉嫌詐欺。", "60-69?", false)]
    [InlineData("阮彥澄", "60＋歲的阮彥澄涉嫌詐欺。", "60-69?", false)]
    [InlineData("阮彥澄", "阮彥澄，60＋歲。", "60-69?", false)]
    [InlineData("阮彥澄", "王大同、阮彥澄分別為25、60＋歲。", "25?,60-69?", false)]
    public void Ages_read_in_a_closed_form_and_the_rest_unread(string name, string text, string ages, bool complete)
    {
        var r = NewsStated.Read(text, [name]);
        Assert.Equal(complete, r.ReadsCompletely);
        Assert.Equal(ages, string.Join(",", r.Ages.Select(a => $"{a.Age}{(a.Upper > a.Age ? $"-{a.Upper}" : "")}{(a.StatedAtEventTime ? "@event" : "")}{(a.Uncertain ? "?" : "")}")));
    }

    [Fact]
    public void The_reading_survives_a_JSON_round_trip()
    {
        var r = NewsStated.Read("被告張文華（男，民國69年5月20日生，身分證統一編號：A123456789號），45歲的張文華遭起訴。", ["張文華"]);

        var json = JsonSerializer.Serialize(r, AmlJson.Options);
        var back = JsonSerializer.Deserialize<NewsStated>(json, AmlJson.Options)!;

        Assert.Equivalent(r, back, strict: true);
        Assert.Equal(json, JsonSerializer.Serialize(back, AmlJson.Options));
        Assert.Contains("\"BIRTH_DATE\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("範例公司副董事長張文華遭判刑。", "副董事長")]
    [InlineData("範例公司獨立董事張文華遭判刑。", "獨立董事")]
    [InlineData("範例公司副總經理張文華遭判刑。", "副總經理")]
    [InlineData("本院審理第1234號被告張文華詐欺案件。", "被告")] // a case number before 被告 is not a word that holds it
    public void Officer_compounds_listed_explicitly_still_qualify(string text, string role)
    {
        Assert.Equal(role, NewsStated.RoleAChildCannotHold(text, ["張文華"]));
    }
}
