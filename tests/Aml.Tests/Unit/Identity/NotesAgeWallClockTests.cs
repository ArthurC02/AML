using Aml.Core.Identity;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using Aml.Infra.Html;

namespace Aml.Tests.Unit.Identity;

[Collection("Wall-clock bounded tests")]
public class NotesAgeWallClockTests
{
    private static readonly PartialDate Child = new(2002, 6, 15);

    private static ScreenedSubject Customer(Document? document = null, PartialDate? dob = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob ?? Child, ["TW"], document, null, null, null, [], []);

    private static SourceProfile Profile(string text, string? label = "Profile", string latin = "Chang Wen-hua", string? other = null) =>
        new("DJ:1", Gender.Male, ["張文華", latin], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Notes: new ProfileNotes($"Last Reviewed Date: 14-Sep-2026 {(other is null ? "" : $"Keywords: {other} ")}Profile: {text}", "名單資料_1.txt:20",
                [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), .. other is null ? Array.Empty<ProfileNotePart>() : [new ProfileNotePart("Keywords", other)], new ProfileNotePart(label, text)]));

    [Fact]
    public void Notes_with_many_dates_are_silent_and_read_in_linear_time()
    {
        var text = string.Concat(Enumerable.Repeat("Chang Wen-hua was charged in 2005. ", 500));
        var started = ThreadTime.Now;
        Assert.Null(HardConflictGate.ImplausibleAgeInNotes(Customer(), Profile(text)));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(1), $"took {took} of processor time");
    }

    // A birth sentence on every line: each is read as a sentence, as a line and from its line start.
    private static ProfileNotes BirthLines(string line, int lines)
    {
        var text = string.Concat(Enumerable.Repeat(line, lines));
        return new("Profile: " + text, "名單資料_1.txt:20", [new ProfileNotePart("Profile", text.Replace('\n', ' ').Trim())]);
    }

    [Theory]
    [InlineData("Chang Wen-hua was born in 1960.\n")] // the person's own birth sentence
    [InlineData("DOB 1960;\n")]                       // the shortest birth sentence: the most lines the cap admits
    [InlineData("He was charged in 2001 ")]           // one sentence of dated acts: each date's look-ahead stays local
    public void Notes_up_to_the_cap_are_read_in_linear_work(string line)
    {
        // n and 4n birth lines, 4n filling the cap: four times the lines must cost about four times the work (cycle count,
        // least of interleaved passes), never the sixteen of quadratic work.
        var lines = (ProfileNotes.MaxCharacters - "Profile: ".Length) / line.Length / Times;
        var (single, doubled) = (BirthLines(line, lines), BirthLines(line, Times * lines));
        Assert.True(doubled.Raw.Length <= ProfileNotes.MaxCharacters);
        string[] names = ["Chang Wen-hua"];
        long Work(ProfileNotes notes)
        {
            var work = ThreadWork.Count;
            Assert.NotNull(NotesEvents.Read(notes, names));
            return ThreadWork.Count - work;
        }
        for (var w = 0; w < 2; w++) (_, _) = (Work(single), Work(doubled));
        var (best, bestDoubled) = (long.MaxValue, long.MaxValue);
        for (var r = 0; r < 5; r++) (best, bestDoubled) = (Math.Min(best, Work(single)), Math.Min(bestDoubled, Work(doubled)));
        var growth = (double)bestDoubled / best;
        Assert.True(growth <= MaxGrowth, $"x{growth:F2} the work for {Times * lines} lines against {lines}");
    }

    private const int Times = 4;

    // No count of work without time is at hand: the cycle count is the thread's own, but under machine load it still moves
    // (cache, frequency). Linear measured x4.1 on both shapes and failed a bound of x5 under load; quadratic growth is x16.
    // x8 leaves linear a margin of about two and fails quadratic by two. A per-sentence scan of the part's sentences,
    // measured x5.9 to x6.1 at this size, passes x8: that regression is no longer caught here.
    private const double MaxGrowth = 8;
}
