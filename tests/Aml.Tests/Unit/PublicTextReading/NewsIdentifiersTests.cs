using Aml.Core.PublicTextReading.Identifiers;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>Identifiers written next to a person's name in made-up news and judgment lines (watchlist-and-adverse-information.md#news-digest).</summary>
[Unit(typeof(NewsIdentifiers))]
public class NewsIdentifiersTests
{
    [Theory]
    [InlineData("被告王大明（男，民國70年1月1日生，身分證統一編號：A123456789號，住臺中市西區民生路1號）涉嫌詐欺。", "王大明",
        "GENDER:男|BIRTH_DATE:民國70年1月1日生|ID_NUMBER:A12*****89|RESIDENCE:住臺中市西區民生路1號")]
    [InlineData("臺中市45歲男子王大明涉嫌詐欺。", "王大明", "GENDER:男|AGE:45歲|RESIDENCE:臺中市")]
    [InlineData("越南籍阮文甲遭起訴。", "阮文甲", "NATIONALITY:越南籍")]
    [InlineData("司機王大明遭逮捕。", "王大明", "OCCUPATION:司機")]
    [InlineData("王大明檢察官表示，全案偵辦中。", "王大明", "OCCUPATION:檢察官")]
    [InlineData("法　官　王大明", "王大明", "OCCUPATION:法官")]
    [InlineData("王大明，男，45歲，涉嫌詐欺。", "王大明", "GENDER:男|AGE:45歲")]
    [InlineData("被告 王大明 男 45歲（民國70年生）", "王大明", "GENDER:男|AGE:45歲")]
    [InlineData("被告 王大明 男 45歲（民國70年生）\n身分證統一編號：A123456789號\n住屏東縣○○鄉○○路1號\n選任辯護人 李小華律師", "王大明",
        "GENDER:男|AGE:45歲|ID_NUMBER:A12*****89|RESIDENCE:住屏東縣○○鄉○○路1號")]
    [InlineData("被告 王大明\n住臺中市西區民生路1號（另案在押）", "王大明", "RESIDENCE:住臺中市西區民生路1號")]
    [InlineData("被告 王大明\n選任辯護人 李小華\n住臺北市", "王大明", "")] // another party's line comes between
    [InlineData("被告 王大明\n臺北市\n", "王大明", "")] // a bare place on its own line is a heading
    [InlineData("警方至王大明位於臺中市西區民生路1號之住處搜索。", "王大明", "RESIDENCE:臺中市西區民生路1號")]
    [InlineData("王大明位於臺中市西區之公司遭搜索。", "王大明", "")]
    [InlineData("王大明位於臺中市西區之公司及住處遭搜索。", "王大明", "")]
    [InlineData("被告 王大明\n身分證統一編號 A123456789\n住臺北市", "王大明", "ID_NUMBER:A12*****89|RESIDENCE:住臺北市")]
    [InlineData("被告 王大明\n\n住臺北市", "王大明", "")] // an empty line ends the party's lines
    [InlineData("王大明今年45歲。", "王大明", "AGE:45歲")]
    // 岁 is the unit 歲 is, in each place an age is read.
    [InlineData("王大明今年45岁。", "王大明", "AGE:45岁")]
    [InlineData("王大明，男，45岁，涉嫌詐欺。", "王大明", "GENDER:男|AGE:45岁")]
    [InlineData("臺中市45岁男子王大明涉嫌詐欺。", "王大明", "GENDER:男|AGE:45岁|RESIDENCE:臺中市")]
    [InlineData("王大明45岁涉嫌詐欺。", "王大明", "AGE:45岁")]
    [InlineData("王大明45足歲涉嫌詐欺。", "王大明", "AGE:45足歲")]
    // At most three digits: white space dropped, 114 45歲 reads 11445歲, no age.
    [InlineData("案號114 45歲男子王大明涉嫌詐欺。", "王大明", "GENDER:男")]
    [InlineData("王大明0912345678歲。", "王大明", "")]
    [InlineData("王姓男子遭起訴。", "王姓男子", "GENDER:男")]
    [InlineData("李姓女子遭起訴。", "王姓男子", "")] // a form the text does not hold says nothing
    [InlineData("被告王大明自陳高職畢業、從事水電工作。", "王大明", "OCCUPATION:水電")]
    [InlineData("被告王大明自陳高職畢業，從事水電工作。", "王大明", "")]
    [InlineData("被告王大明擔任車手，提領款項。", "王大明", "")]
    [InlineData("被告王大明從事虛擬貨幣買賣。", "王大明", "")]
    [InlineData("未滿18歲王小明遭查獲。", "王小明", "")]
    [InlineData("王大明（化名）報案。", "王大明", "")]
    [InlineData("王大明涉嫌詐欺。", "王大明", "")]
    [InlineData("王大明（A123456789 某某公司職員，男）", "王大明", "GENDER:男")]
    [InlineData("王大明（某某公司負責人）", "王大明", "EMPLOYER:某某公司負責人")]
    [InlineData("王大明（涉嫌詐欺某某銀行款項）", "王大明", "")]
    [InlineData("王大明，昨天前往臺北市，警方到場。", "王大明", "")]
    [InlineData("王大明（住院治療）", "王大明", "")]
    [InlineData("被告王大明與李小華共犯，李小華現擔任店員。", "王大明", "")]
    [InlineData("王大明之妻擔任教師。", "王大明", "")]
    public void Reads_what_is_written_next_to_the_name(string text, string form, string expected)
    {
        var found = NewsIdentifiers.Read(text, [form]).Select(i => $"{Code(i.Kind)}:{i.Text ?? i.Number}");

        Assert.Equal(expected, string.Join("|", found));
    }

    // A mask written Ｏ is read in either width: the reading fold writes it O, and the ID-number and address masks take O
    // (at a masked position only: O is also the first letter of an ID number). Each row reads what it read before the fold.
    [Theory]
    [InlineData("被告王大明（A1234ＯＯＯ78）涉嫌詐欺。", "ID_NUMBER:A12*****78")]
    [InlineData("被告王大明（A1234OOO78）涉嫌詐欺。", "ID_NUMBER:A12*****78")]
    [InlineData("被告王大明（Ａ１２３ＯＯＯＯ７８）涉嫌詐欺。", "ID_NUMBER:A12*****78")]
    [InlineData("被告王大明（A12345ＯＯＯ78）涉嫌詐欺。", "")]
    [InlineData("被告王大明（O123456789）涉嫌詐欺。", "ID_NUMBER:O12*****89")]    // O as the first letter: an ordinary ID number
    [InlineData("被告王大明（住臺北市中山區ＯＯ路）涉嫌詐欺。", "RESIDENCE:住臺北市中山區OO路")]
    [InlineData("被告王大明（住臺北市中山區OO路）涉嫌詐欺。", "RESIDENCE:住臺北市中山區OO路")]
    [InlineData("被告王大明（居住OOO Ltd）涉嫌詐欺。", "")]                     // a Latin word is no masked place
    [InlineData("警方至王大明位於臺北市中山區ＯＯ路之住處搜索。", "RESIDENCE:臺北市中山區OO路")]
    public void A_mask_letter_is_read_in_either_width(string text, string expected) =>
        Assert.Equal(expected, string.Join("|", NewsIdentifiers.Read(text, ["王大明"]).Select(i => $"{Code(i.Kind)}:{i.Text ?? i.Number}")));

    // A name form is searched as its reading fold, the form of the read text: the Profile's 李 written as the compatibility
    // ideograph U+F9E1, or its letters full-width, meets the text's 李 and ASCII letters.
    [Theory]
    [InlineData("李小四（男，45歲）涉嫌詐欺。", "\U0000F9E1小四", "GENDER:男|AGE:45歲")]
    [InlineData("Chang Wen-hua（男，45歲）涉嫌詐欺。", "Ｃｈａｎｇ Ｗｅｎ-ｈｕａ", "GENDER:男|AGE:45歲")]
    public void A_name_form_is_searched_in_its_reading_fold(string text, string form, string expected) =>
        Assert.Equal(expected, string.Join("|", NewsIdentifiers.Read(text, [form]).Select(i => $"{Code(i.Kind)}:{i.Text ?? i.Number}")));

    // Read only at whole mentions: every birth-date form stands after the name behind a bracket, a comma or a space, so the
    // left side is the open one (WholeMentions.IsWholeOnLeft). Text → what is read with, without the flag.
    [Theory]
    [InlineData("歐陽張文華（1995年3月1日生）涉嫌詐欺。", "", "BIRTH_DATE:1995年3月1日生")]
    [InlineData("歐陽張文華，民國84年3月1日出生。", "", "BIRTH_DATE:民國84年3月1日出生")]
    [InlineData("歐陽張文華 1995年生 涉嫌詐欺。", "", "BIRTH_DATE:1995年生")]
    [InlineData("歐陽張文華，84年次。", "", "BIRTH_DATE:84年次")]
    [InlineData("被告張文華（1995年3月1日生）涉嫌詐欺。", "BIRTH_DATE:1995年3月1日生", "BIRTH_DATE:1995年3月1日生")]
    [InlineData("張文華，民國84年3月1日出生。", "BIRTH_DATE:民國84年3月1日出生", "BIRTH_DATE:民國84年3月1日出生")]
    [InlineData("與張文華 1995年生 涉嫌詐欺。", "BIRTH_DATE:1995年生", "BIRTH_DATE:1995年生")]
    [InlineData("１張文華，84年次。", "BIRTH_DATE:84年次", "BIRTH_DATE:84年次")] // a digit, full width or not, before an ideograph name
    [InlineData("歐陽張文華（1995年3月1日生）。張文華（1996年生）。", "BIRTH_DATE:1996年生", "BIRTH_DATE:1995年3月1日生|BIRTH_DATE:1996年生")]
    public void Whole_mentions_only_skips_a_name_that_may_end_another(string text, string with, string without)
    {
        string Found(bool whole) => string.Join("|", NewsIdentifiers.Read(text, ["張文華"], wholeMentions: whole).Select(i => $"{Code(i.Kind)}:{i.Text}"));

        Assert.Equal((with, without), (Found(true), Found(false)));
    }

    // Every bound that may leave something next to a name unread reports it. Case → whether the read was bounded.
    [Theory]
    [InlineData("complete", false)]
    [InlineData("forms", true)]        // 21 forms, 20 read
    [InlineData("occurrences", true)]  // 201 occurrences, 200 read
    [InlineData("found", true)]        // a 21st identifier
    [InlineData("bracket", true)]      // 13 bracket items, 12 read
    [InlineData("comma", true)]        // 7 comma items, all identifiers, 6 read
    [InlineData("window", true)]       // a bracket left open past the 200-character window
    [InlineData("commaEnds", false)]   // a comma list ended by another clause is read whole
    public void Reports_a_read_a_bound_stopped(string bound, bool expected)
    {
        (string Text, string[] Forms) c = bound switch
        {
            "complete" => ("張文華（男，1995年生）。", ["張文華"]),
            "forms" => ("張文華（男）。", ["張文華", .. Enumerable.Range(0, 20).Select(i => $"甲乙{(char)('丙' + i)}")]),
            "occurrences" => (string.Concat(Enumerable.Repeat("張文華。", 201)), ["張文華"]),
            "found" => (string.Concat(Enumerable.Range(1950, 21).Select(y => $"張文華（{y}年生）。")), ["張文華"]),
            "bracket" => ($"張文華（{string.Join("，", Enumerable.Repeat("男", 13))}）。", ["張文華"]),
            "comma" => ($"張文華，{string.Join("，", Enumerable.Repeat("男", 7))}。", ["張文華"]),
            "window" => ($"張文華（男{new string('甲', 250)}", ["張文華"]),
            _ => ("張文華，男，涉嫌詐欺，1995年生。", ["張文華"]),
        };
        var bounded = false;

        NewsIdentifiers.Read(c.Text, c.Forms, bounded: () => bounded = true);

        Assert.Equal(expected, bounded);
    }

    [Fact]
    public void A_one_character_form_is_not_read()
    {
        Assert.Empty(NewsIdentifiers.Read("王（男，45歲）", ["王"]));
    }

    private static string Code(NewsIdentifierKind k) => k switch
    {
        NewsIdentifierKind.BirthDate => "BIRTH_DATE",
        NewsIdentifierKind.IdNumber => "ID_NUMBER",
        _ => k.ToString().ToUpperInvariant(),
    };
}
