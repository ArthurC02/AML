using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.IdentityAdjudication;

// docs/domain/identity-rules.md#birth-date-stated-in-the-profile-notes
[Integration(typeof(IdentityDecisionPolicy))]
public class NotesBirthSweepTests
{
    private static readonly Document Id = new("TW_NATIONAL_ID", "A123456789", "TW");

    private static readonly (string Name, PartialDate? Dob)[] CustomerDobs =
        [("1980-05-20", new(1980, 5, 20)), ("1980-05", new(1980, 5)), ("1980", new(1980)), ("none", null)];

    private enum Relation { Agrees, WithinTwoYears, MoreThanTwoYearsOff }

    private static readonly string[] Precisions = ["year", "month", "day"];

    private static readonly bool[] Both = [true, false];

    [Fact]
    public void A_far_birth_date_in_the_notes_only_blocks_a_match_and_never_gives_no_match()
    {
        var statements = (from relation in Enum.GetValues<Relation>() from precision in Precisions select (Relation: (Relation?)relation, Precision: precision))
            .Append((null, "no birth sentence")).ToList();
        var space = (from customer in CustomerDobs
                     from statement in statements
                     from withId in Both
                     select (Customer: customer, Statement: statement, WithId: withId)).ToList();
        var violation = space.Select(c => (c, Result: Decide(c.Customer.Dob, c.Statement.Relation, c.Statement.Precision, c.WithId)))
            .Select(x => (x.c, x.Result, Problem: Problem(x.c.Customer.Dob is not null && x.c.Statement.Relation == Relation.MoreThanTwoYearsOff, x.c.WithId, x.Result,
                Decide(x.c.Customer.Dob, null, "", x.c.WithId, withNotes: false).Decision)))
            .FirstOrDefault(x => x.Problem is not null);
        Assert.True(violation.Problem is null,
            $"customer born {violation.c.Customer.Name}, notes birth date {violation.c.Statement.Relation?.ToString() ?? "absent"} at {violation.c.Statement.Precision} precision, "
            + $"{(violation.c.WithId ? "agreeing national ID" : "no document")}: got {violation.Result?.Decision} [{string.Join(",", violation.Result?.ReasonCodes ?? [])}], expected {violation.Problem}");
        Assert.Equal(80, space.Count);
    }

    private static string? Problem(bool noted, bool withId, IdentityResult r, IdentityDecision withoutNotes)
    {
        if (noted != r.ReasonCodes.Contains(ReasonCodes.NotesBirthDateConflict)) return noted ? ReasonCodes.NotesBirthDateConflict : $"no {ReasonCodes.NotesBirthDateConflict}";
        // A date not recorded adds nothing: the pair decides as it does without the notes.
        var expected = !noted ? withoutNotes : withId ? IdentityDecision.ProbableMatch : IdentityDecision.Review;
        return r.Decision == expected ? null : $"{expected}{(noted ? "" : ", as without the notes")}";
    }

    private static IdentityResult Decide(PartialDate? customerDob, Relation? relation, string precision, bool withId, bool withNotes = true)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, customerDob, ["TW"], withId ? Id : null, null, null, null, [], []);
        var text = relation is { } r ? $"Chang Wen-hua was born {Written(r, precision)}." : "Chang Wen-hua was charged with fraud.";
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華", "Chang Wen-hua"], [], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Documents: withId ? [Id] : null,
            Notes: !withNotes ? null : new ProfileNotes($"Last Reviewed Date: 14-Sep-2026 Profile: {text}", "名單資料_1.txt:20",
                [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), new ProfileNotePart("Profile", text)]));
        return IdentityDecisionPolicy.Decide(s, p, []);
    }

    private static string Written(Relation relation, string precision)
    {
        var year = relation switch { Relation.Agrees => 1980, Relation.WithinTwoYears => 1979, _ => 1950 };
        return precision switch { "year" => $"in {year}", "month" => $"in May {year}", _ => $"on 20 May {year}" };
    }
}
