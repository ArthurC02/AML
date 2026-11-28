using Aml.Core.Identity;
using Aml.Core.Screening;
using Aml.Core.Shared;
using Aml.Infra.Txt;

namespace Aml.Tests.Synthetic;

/// <summary>
/// The real-shape synthetic set (docs/plan/poc-delivery-plan.md#real-shape-synthetic-set): the readers get every value
/// the generator wrote in a real export's layout, and the analysis reads every news item of a Profile.
/// </summary>
public class RealShapeSetTests
{
    private static readonly Lazy<IReadOnlyList<RealShapeCase>> Set = new(SyntheticCaseGenerator.RealShape);

    [Fact]
    public void The_real_shape_generator_is_deterministic_and_separate()
    {
        var cases = Set.Value;
        Assert.Equal(SyntheticCaseGenerator.Digest([.. cases.Select(c => c.Case)]), SyntheticCaseGenerator.Digest([.. SyntheticCaseGenerator.RealShape().Select(c => c.Case)]));
        Assert.Equal((63, 10, 34), (cases.Count, cases.Count(c => c.News.Count == 2), cases.Count(c => c.Case.Candidates[0].SamePerson)));
        Assert.Equal("5272754F5131C4A4", SyntheticCaseGenerator.Digest([.. cases.Select(c => c.Case)]));
        // The Cases before the death-opening ones keep their digest.
        Assert.Equal("DB11066B5F7E1AEB", SyntheticCaseGenerator.Digest([.. cases.Take(SyntheticCaseGenerator.RealShapeCount + SyntheticCaseGenerator.DatedRoleCases.Length
            + SyntheticCaseGenerator.NotesEventCases.Length + SyntheticCaseGenerator.NotesBirthCases.Length).Select(c => c.Case)]));
        // The Cases before the notes-birth ones keep their digest.
        Assert.Equal("F15748E64F39BB5B", SyntheticCaseGenerator.Digest([.. cases.Take(SyntheticCaseGenerator.RealShapeCount + SyntheticCaseGenerator.DatedRoleCases.Length + SyntheticCaseGenerator.NotesEventCases.Length).Select(c => c.Case)]));
        // The plain and dated-role Cases keep their digest: the notes-event Cases come after them.
        Assert.Equal("8F2C3008CF9B0BB5", SyntheticCaseGenerator.Digest([.. cases.Take(SyntheticCaseGenerator.RealShapeCount + SyntheticCaseGenerator.DatedRoleCases.Length).Select(c => c.Case)]));
        // The first 20 have their own digest, independent of the dated-role Cases after them.
        Assert.Equal("1F854D1C0FEF1703", SyntheticCaseGenerator.Digest([.. cases.Take(SyntheticCaseGenerator.RealShapeCount).Select(c => c.Case)]));
    }

    [Fact]
    public void A_child_customer_against_a_namesake_a_dated_item_reads_as_a_sentenced_director_or_a_defendant_is_hinted_not_concluded()
    {
        var outcomes = SyntheticMeasure.Run([.. Set.Value.Select(c => c.Case)], SyntheticAssumptions.Default.AsOf);
        string KindOf(PairOutcome o) => o.Truth.Tags.FirstOrDefault(t => t.StartsWith("dated-role:", StringComparison.Ordinal) || t.StartsWith("notes-event:", StringComparison.Ordinal)
            || t.StartsWith("notes-birth:", StringComparison.Ordinal) || t.StartsWith("death-opening:", StringComparison.Ordinal)) ?? "plain";
        static bool Hinted(PairOutcome o) => o.Hit!.Identity.Evidence.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail == ReasonCodes.AgeImplausibleAtDocument;
        // Advisory: every hinted pair is REVIEW on row 1; the only NO_MATCHes are 3 plain strangers whose Profile gender is
        // opposite to the customer's (GENDER_CONFLICT, user 2026-11-28).
        Assert.All(outcomes.Where(Hinted), o => Assert.Equal((IdentityDecision.Review, 1), (o.Hit!.Identity.Decision, o.Hit.Identity.Stage3Row)));
        var noMatch = outcomes.Where(o => o.Hit!.Identity.Decision == IdentityDecision.NoMatch).ToList();
        Assert.Equal(3, noMatch.Count);
        Assert.All(noMatch, o => Assert.Equal((ReasonCodes.GenderConflict, false, "plain"), (o.Hit!.Identity.HardConflict!, o.Truth.SamePerson, KindOf(o))));
        // What-if, for the later decision: the hinted pairs, which a veto would conclude NO_MATCH (all strangers here).
        var byKind = outcomes.GroupBy(KindOf).ToDictionary(g => g.Key, g => (g.Count(), g.Count(Hinted)));
        Assert.DoesNotContain(outcomes, o => o.Truth.SamePerson && Hinted(o));
        Assert.Equal(new Dictionary<string, (int, int)>
        {
            ["plain"] = (20, 0),
            ["dated-role:ChildDirector"] = (4, 4),
            ["dated-role:ChildDefendant"] = (2, 2),
            ["dated-role:ChildVictim"] = (2, 0),
            ["dated-role:ChildJudge"] = (2, 0),
            ["dated-role:AdultDirector"] = (2, 0),
            // From the Profile notes: the three strangers hinted; the same-person traps (a relative's conviction, a company's
            // founding, the review date, the person's birth, a law named by year, 30 or 15 at the event, a later event only,
            // no dates) never.
            ["notes-event:ChargedAtThree"] = (1, 1),
            ["notes-event:ActsBeforeBirth"] = (1, 1),
            ["notes-event:ConvictedAtTen"] = (1, 1),
            ["notes-event:RelativeConviction"] = (1, 0),
            ["notes-event:CompanyFounded"] = (1, 0),
            ["notes-event:ReviewDate"] = (1, 0),
            ["notes-event:PersonsBirth"] = (1, 0),
            ["notes-event:LawByYear"] = (1, 0),
            ["notes-event:ThirtyAtEvent"] = (1, 0),
            ["notes-event:FifteenAtEvent"] = (1, 0),
            ["notes-event:LaterEventOnly"] = (1, 0),
            ["notes-event:NoDates"] = (1, 0),
            // A birth date the notes state: never hinted (an adult customer).
            ["notes-birth:FarFullDate"] = (1, 0),
            ["notes-birth:FarYear"] = (1, 0),
            ["notes-birth:LabelForm"] = (1, 0),
            ["notes-birth:BornLater"] = (1, 0),
            ["notes-birth:OwnBirthDate"] = (1, 0),
            ["notes-birth:RelativeBirth"] = (1, 0),
            ["notes-birth:RelativeLabelLine"] = (1, 0),
            ["notes-birth:PronounAfterRelative"] = (1, 0),
            ["notes-birth:Namesake"] = (1, 0),
            ["notes-birth:YearTypo"] = (1, 0),
            ["notes-birth:FarAndNear"] = (1, 0),
            ["notes-birth:DifferentNamesake"] = (1, 0),
            ["notes-birth:FatherWithHonorific"] = (1, 0),
            ["notes-birth:LongerName"] = (1, 0),
            // A death before the account opening: never hinted (an adult customer, no dated event).
            ["death-opening:DiedYearsBefore"] = (1, 0),
            ["death-opening:DiedYearBefore"] = (1, 0),
            ["death-opening:DiedAfterOpening"] = (1, 0),
            ["death-opening:DeceasedWithoutDate"] = (1, 0),
            ["death-opening:DiedOpeningYear"] = (1, 0),
        }, byKind);
        Assert.DoesNotContain(outcomes, o => o.Truth.SamePerson && o.Hit!.Identity.Decision == IdentityDecision.NoMatch);
    }

    [Fact]
    public void A_birth_date_the_notes_state_for_the_person_signals_strangers_and_no_same_person_trap()
    {
        var outcomes = SyntheticMeasure.Run([.. Set.Value.Select(c => c.Case)], SyntheticAssumptions.Default.AsOf)
            .Where(o => o.Truth.Tags.Any(t => t.StartsWith("notes-birth:", StringComparison.Ordinal))).ToList();
        static bool Signalled(PairOutcome o) => o.Hit!.Identity.ReasonCodes.Contains(ReasonCodes.NotesBirthDateConflict);
        // Recorded, never concluded: every pair is REVIEW without a hard conflict.
        Assert.All(outcomes, o => Assert.Equal((IdentityDecision.Review, (string?)null), (o.Hit!.Identity.Decision, o.Hit.Identity.HardConflict)));
        // Strangers whose notes state their own far birth date (full date, year, label form, a later date): signalled 4/4.
        // Same-person traps (the customer's own date, a relative's, one only a label or a pronoun ties, a namesake's, a year
        // within tolerance, a far date beside the customer's own, "A different …", a father "Mr. …", a longer name ending
        // with the form): signalled 0/10.
        Assert.Equal(((4, 4), (0, 10)), ((outcomes.Count(o => !o.Truth.SamePerson && Signalled(o)), outcomes.Count(o => !o.Truth.SamePerson)),
            (outcomes.Count(o => o.Truth.SamePerson && Signalled(o)), outcomes.Count(o => o.Truth.SamePerson))));
        // What-if, not enabled: a NO_MATCH on the signal would decide right / wrong.
        Assert.Equal((4, 0), (outcomes.Count(o => Signalled(o) && !o.Truth.SamePerson), outcomes.Count(o => Signalled(o) && o.Truth.SamePerson)));
    }

    [Fact]
    public void A_death_before_the_account_opening_signals_strangers_and_no_same_person_trap()
    {
        var all = SyntheticMeasure.Run([.. Set.Value.Select(c => c.Case)], SyntheticAssumptions.Default.AsOf);
        static bool Signalled(PairOutcome o) => o.Hit!.Identity.ReasonCodes.Contains(ReasonCodes.DeathBeforeAccountOpening);
        // Only the death-opening Cases carry an account-opening date: nothing else is signalled.
        var outcomes = all.Where(o => o.Truth.Tags.Any(t => t.StartsWith("death-opening:", StringComparison.Ordinal))).ToList();
        Assert.Equal(outcomes.Count(Signalled), all.Count(Signalled));
        // Recorded, never concluded: every pair is REVIEW without a hard conflict.
        Assert.All(outcomes, o => Assert.Equal((IdentityDecision.Review, (string?)null), (o.Hit!.Identity.Decision, o.Hit.Identity.HardConflict)));
        // Strangers who died years before the opening (a full date, a year): signalled 2/2. Same-person traps (died after
        // the opening, deceased without a date, died in the opening year by year only): signalled 0/3.
        Assert.Equal(((2, 2), (0, 3)), ((outcomes.Count(o => !o.Truth.SamePerson && Signalled(o)), outcomes.Count(o => !o.Truth.SamePerson)),
            (outcomes.Count(o => o.Truth.SamePerson && Signalled(o)), outcomes.Count(o => o.Truth.SamePerson))));
        // What-if, not enabled: a NO_MATCH on the signal would decide right / wrong.
        Assert.Equal((2, 0), (outcomes.Count(o => Signalled(o) && !o.Truth.SamePerson), outcomes.Count(o => Signalled(o) && o.Truth.SamePerson)));
    }

    [Fact]
    public void What_if_a_notes_event_concluded_counted_and_not_enabled()
    {
        // Measurement only: the pairs a concluding version would decide NO_MATCH, right (strangers) and wrong (the same person).
        var ages = Set.Value.Select(c =>
        {
            var input = TxtCaseReader.ReadFiles(c.Case.Files);
            var t = c.Case.Candidates[0];
            return (t.SamePerson, Age: HardConflictGate.ImplausibleAgeInNotes(input.Subject, input.Profiles[t.ProfileId])?.MaxAge);
        }).ToList();
        (int Right, int Wrong) WhatIf(int under) => (ages.Count(a => !a.SamePerson && a.Age < under), ages.Count(a => a.SamePerson && a.Age < under));
        Assert.Equal((1, 0), WhatIf(0));  // not yet born at the earliest event
        Assert.Equal((3, 0), WhatIf(HardConflictGate.MinimumRoleAge)); // under 14
    }

    [Fact]
    public void Every_value_written_is_read()
    {
        foreach (var c in Set.Value)
        {
            var input = TxtCaseReader.ReadFiles(c.Case.Files);
            var s = input.Subject;
            Assert.Equal(c.Alias is null ? [] : [c.Alias], s.Aliases);
            Assert.Equal((c.Title, c.BirthPlace, c.Opened), (s.Title, s.BirthPlace, s.AccountOpenedOn));
            Assert.Empty(s.Findings); // no UNSUPPORTED_ATTACHMENT: every numbered news file is read

            var t = c.Case.Candidates[0];
            var p = input.Profiles[t.ProfileId];
            Assert.Equal(c.NoteLabels, p.Notes!.Parts.Select(x => x.Label!));
            Assert.Equal((c.Deceased, "TW"), (p.Deceased, Assert.Single(p.ResidenceCountries!)));
            Assert.Empty(p.Findings);

            var news = input.NewsByProfileId[t.ProfileId];
            Assert.Equal(c.News.Select(n => (n.Published, n.Publisher, n.Title)), news.Select(n => (n.PublishedOn!.Value, n.Publisher!, n.Title)));
            Assert.All(news, n => Assert.DoesNotContain("UI 3.2.1", n.Text, StringComparison.Ordinal));

            Assert.Equal([("是否符合名單", c.Decision), ("理由", c.Reason)], input.ImportedDecisions.Select(d => (d.Field, d.Value)));
            Assert.All(input.ImportedDecisions, d => Assert.Equal(t.ProfileId, d.ProfileId));
        }
    }

    [Fact]
    public void The_analysis_reads_every_item()
    {
        var outcomes = SyntheticMeasure.Run([.. Set.Value.Select(c => c.Case)], SyntheticAssumptions.Default.AsOf);
        Assert.All(outcomes, o => Assert.Empty(o.FieldErrors));
        Assert.Equal((10, 10), (outcomes.Count(o => o.StageRight == true), outcomes.Count(o => o.StageRight is not null)));

        // An article that indicts and a release that convicts: the stage is the reviewer's to read, not one item's.
        var two = outcomes.Where(o => Set.Value.Single(c => c.Case == o.Case).News.Count == 2).ToList();
        Assert.All(two, o =>
        {
            var c = Assert.Single(o.Hit!.Conditions, x => x.Type == ListType.AdverseMedia);
            Assert.Equal(LegalStage.Unknown, c.LegalStage);
            Assert.Contains(SourceConditions.NewsItemsDiffer, c.ReasonCodes);
        });
        Assert.Equal(10, two.Count);

        // Nothing in the new fields concludes: no pair of the same person is NO_MATCH.
        Assert.DoesNotContain(outcomes, o => o.Truth.SamePerson && o.Hit!.Identity.Decision == IdentityDecision.NoMatch);
    }
}
