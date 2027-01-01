using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Integration.IdentityAdjudication;

[Integration(typeof(IdentityDecisionPolicy), Rule = "comparison-rules.md#birth-date-stated-in-the-profile-notes")]
public class NotesBirthLayoutTests
{
    private static bool BreaksBefore(int mask, int word) => ((mask >> (word - 1)) & 1) == 1;

    private static string Gap(int mask, int word) => BreaksBefore(mask, word) ? "\n" : " ";

    private static string Laid(string[] words, int mask) => string.Concat(words.Select((w, i) => i == 0 ? w : Gap(mask, i) + w));

    private static IdentityResult Decide(string text) =>
        IdentityDecisionPolicy.Decide(Customer() with { Identification = StatedId }, TxtProfile("Profile: " + text) with { Identifications = [StatedId] });

    private static bool Blocked(IdentityResult r) => r.Decision == IdentityDecision.ProbableMatch
        && r.ReasonCodes.SequenceEqual([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.NotesBirthDateConflict]);

    [Theory]
    [InlineData(new[] { "Previous entry", "Chang", "Wen-hua", "was", "born", "in", "1950." }, 1, 32)]
    [InlineData(new[] { "Prior entry", "Second entry", "Chang", "Wen-hua", "was", "born", "on", "12", "March", "1950." }, 2, 256)]
    public void Every_layout_of_a_birth_statement_on_a_new_line_is_read(string[] words, int name, int expected)
    {
        var layouts = Enumerable.Range(0, 1 << (words.Length - 1)).Select(mask => (Mask: mask, Result: Decide(Laid(words, mask)))).ToList();
        Assert.Equal(expected, layouts.Count(l => BreaksBefore(l.Mask, name) && Blocked(l.Result)));
        Assert.DoesNotContain(layouts, l => l.Result.Decision == IdentityDecision.NoMatch);
    }
}
