using Aml.Core.Cases;
using Aml.Core.Identity;
using Aml.Core.Shared;
using Aml.Core.Subjects;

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
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(HardConflictGate.ImplausibleAgeInNotes(Customer(), Profile(text)));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.Elapsed}");
    }
}
