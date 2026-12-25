using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(NotesEvents))]
public class NotesReadingTests
{
    private static NotesEvents.Reading ReadPart(string? label, string withBreaks, string[] latin) =>
        NotesEvents.Read(new ProfileNotes($"{(label is null ? "" : label + ": ")}{withBreaks}", "名單資料_1.txt:20",
            [new ProfileNotePart(label, withBreaks.Replace('\n', ' '))]), latin.Length == 0 ? ["Chang Wen-hua"] : latin)!;

    private static NotesEvents.Reading Read(string withBreaks, params string[] latin) => ReadPart("Profile", withBreaks, latin);

    private static string[] Shown(IEnumerable<NotesEvents.Event> events) => [.. events.Select(e => $"{e.On.Year}:{e.Act}:{e.Location.Split(' ')[^2]}")];

    [Theory]
    [InlineData("Chang Wen-hua resigned. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua resigned. \"He was charged in 2005,\" a report said.", "2005:charged:2")]
    [InlineData("Chang Wen-hua resigned. (He was charged in 2005.)", "2005:charged:2")]
    [InlineData("Chang Wen-hua moved abroad approx. ten years ago and was charged in 2005.", "2005:charged:1")]
    [InlineData("Chang Wen-hua resigned in 2001. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua resigned;; he was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua met Mr. Lin. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua met Mrs. Lin. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua met Ms. Lin. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua met Dr. Lin. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua met Prof. Lin. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua met Lin Jr. Yesterday he was charged in 2005.", "2005:charged:1")]
    [InlineData("Chang Wen-hua met Lin Sr. Yesterday he was charged in 2005.", "2005:charged:1")]
    [InlineData("Chang Wen-hua met St. Lin. He was charged in 2005.", "2005:charged:2")]
    [InlineData("Chang Wen-hua was\ncharged in 2005.", "2005:charged:1")]
    [InlineData("Chang Wen-hua was charged in 2005, as noted.", "2005:charged:1")]
    [InlineData("Chang Wen-hua defrauded investors between 2003 and 2006.", "2003:defrauded:1,2006:defrauded:1")]
    public void Events_are_read_sentence_by_sentence(string text, string events)
    {
        var reading = NotesEvents.Read(new ProfileNotes($"Profile: {text}", "名單資料_1.txt:20", [new ProfileNotePart("Profile", text)]), ["Chang Wen-hua"])!;
        Assert.Equal(events.Split(','), Shown(reading.Events));
    }

    [Theory]
    [InlineData("January", 1)]
    [InlineData("February", 2)]
    [InlineData("March", 3)]
    [InlineData("April", 4)]
    [InlineData("May", 5)]
    [InlineData("June", 6)]
    [InlineData("July", 7)]
    [InlineData("August", 8)]
    [InlineData("September", 9)]
    [InlineData("October", 10)]
    [InlineData("November", 11)]
    [InlineData("December", 12)]
    public void Each_month_name_gives_its_month(string month, int number)
    {
        Assert.Equal([new NotesEvents.Event(new PartialDate(2005, number, 12), "charged", "名單資料_1.txt:20 Profile 第 1 句")],
            Read($"Chang Wen-hua was charged on 12 {month} 2005.").Events);
    }

    [Fact]
    public void A_three_letter_token_refers_to_the_person()
    {
        Assert.Equal(["2005:charged:1"], Shown(Read("Wen was charged in 2005.", "Chang Wen hua").Events));
    }

    [Theory]
    [InlineData("Chang Wen-hua was born in 1950 and defrauded investors in 2004.", "Chang Wen-hua", "1950:born:1")]
    [InlineData("Chang Wenhua was born in 1950.", "Chang Wenhua", "1950:born:1")]
    [InlineData("Chang Wen-hua was born in 1950.", "Zhang Wenhua|Chang Wen-hua", "1950:born:1")]
    [InlineData("Prior entry. Chang Wen-hua was born in 1950\nHis father was a teacher.", "Chang Wen-hua", "1950:born:2")]
    [InlineData("Prior entry\nChang Wen-hua was born\nin 1950。His father was a teacher.", "Chang Wen-hua", "1950:born:1")]
    [InlineData("Prior entry\nChang Wen-hua was born\nin 1950 {x}", "Chang Wen-hua", "1950:born:1")]
    [InlineData("Prior entry\nChang\nWen-hua\nwas\nborn\nin\n1950\nHis father was a teacher.", "Chang Wen-hua", "")]
    public void The_persons_own_birth_date_is_read(string text, string latin, string births)
    {
        var reading = Read(text.Replace("{x}", new string('x', 400), StringComparison.Ordinal), latin.Split('|'));
        Assert.Equal(births.Length == 0 ? [] : births.Split(','), Shown(reading.PersonBirths));
    }

    [Fact]
    public void The_part_before_the_first_label_keeps_its_line_breaks()
    {
        Assert.Equal([new NotesEvents.Event(new PartialDate(1950), "born", "名單資料_1.txt:20 附註 第 1 句")],
            ReadPart(null, "His father,\nChang Wen-hua, was born in 1950.", []).PersonBirths);
    }

    [Fact]
    public void No_partial_token_is_read_at_the_look_ahead_bound()
    {
        Assert.Empty(Read("Born" + string.Concat(Enumerable.Repeat(" a", 143)) + " 1950-02-31.").BirthDates);
        var token = Read("Prior entry\n" + new string('x', 150) + "born" + new string('x', 200) + " 1950.");
        Assert.Equal((0, 0), (token.BirthDates.Count, token.PersonBirths.Count));
    }

    [Fact]
    public void A_token_ending_one_past_the_bound_is_left_out()
    {
        Assert.Empty(Read("Born " + string.Concat(Enumerable.Repeat(" a", 142)) + " 1950-02-31.").BirthDates);
        var name = "Chang " + new string('w', 279);
        Assert.Empty(Read("Prior entry\n" + name + " born\n1950-02-03 x", name).PersonBirths);
    }

    [Theory]
    [InlineData("Chang Wen-hua was born in 1950\n")]
    [InlineData("\nPrior\nChang Wen-hua was born\nin 1950\nHis father was a teacher.")]
    public void A_leading_or_trailing_line_break_keeps_the_line_starts(string withBreaks)
    {
        var reading = NotesEvents.Read(new ProfileNotes(withBreaks, "名單資料_1.txt:20", [new ProfileNotePart("Profile", withBreaks.Replace('\n', ' '))]), ["Chang Wen-hua"])!;
        Assert.Equal(["1950:born:1"], Shown(reading.PersonBirths));
    }
}
