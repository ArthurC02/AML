using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Infra.SharedKernel.Html;
using static Aml.Tests.NotesAgeInputs;

namespace Aml.Tests.Performance.IdentityAdjudication;

[Collection("Wall-clock bounded tests")]
[Performance(typeof(TemporalConsistency))]
public class NotesAgeWallClockTests
{
    [Fact]
    public void Notes_with_many_dates_are_silent_and_read_in_linear_time()
    {
        var text = string.Concat(Enumerable.Repeat("Chang Wen-hua was charged in 2005. ", 500));
        var started = ThreadTime.Now;
        Assert.Null(TemporalConsistency.ImplausibleAgeInNotes(Customer(), Profile(text)));
        var took = ThreadTime.Now - started;
        Assert.True(took < TimeSpan.FromSeconds(1), $"took {took} of processor time");
    }

    private static ProfileNotes BirthLines(string line, int lines)
    {
        var text = string.Concat(Enumerable.Repeat(line, lines));
        return new("Profile: " + text, "名單資料_1.txt:20", [new ProfileNotePart("Profile", text.Replace('\n', ' ').Trim())]);
    }

    [Theory]
    [InlineData("Chang Wen-hua was born in 1960.\n")]
    [InlineData("DOB 1960;\n")]
    [InlineData("He was charged in 2001 ")]
    public void Notes_up_to_the_cap_are_read_in_linear_work(string line)
    {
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

    private const double MaxGrowth = 8;
}
