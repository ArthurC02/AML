using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Tests.Synthetic;
using static Aml.Core.IdentityAdjudication.IdentityDecision;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalyzer), typeof(TxtCaseReader))]
public class AdversarialSetTests
{
    private sealed record Row(string Kind, bool Same, PairOutcome Outcome, ScreenedSubject Subject)
    {
        public bool Realistic => SyntheticCaseGenerator.AdversarialKinds.Single(k => k.Code == Kind).Realistic;
    }

    private static readonly Lazy<IReadOnlyList<SyntheticCase>> Cases = new(SyntheticCaseGenerator.Adversarial);

    private static readonly Lazy<List<Row>> Rows = new(() =>
        [.. SyntheticMeasure.Run(Cases.Value, SyntheticAssumptions.Default.AsOf)
            .Select(o => new Row(o.Case.Candidates[0].Tags[0][4..], o.Truth.SamePerson, o, TxtCaseReader.ReadFiles(o.Case.Files).Subject))]);

    private static string Code(IdentityResult id)
    {
        if (id.HardConflict is not { } h) return id.ReasonCodes[0];
        return id.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade) ? $"{h}+{ReasonCodes.SourceQualityDowngrade}" : h;
    }

    [Fact]
    public void The_adversarial_generator_is_deterministic_and_separate()
    {
        var cases = Cases.Value;
        Assert.Equal(SyntheticCaseGenerator.Digest(cases), SyntheticCaseGenerator.Digest(SyntheticCaseGenerator.Adversarial()));
        Assert.Equal((335, 115), (cases.Count, cases.Count(c => c.Candidates[0].SamePerson)));
        Assert.Equal(SyntheticCaseGenerator.AdversarialKinds.ToDictionary(k => k.Code, k => k.Count),
            cases.GroupBy(c => c.Candidates[0].Tags[0][4..]).ToDictionary(g => g.Key, g => g.Count()));
        Assert.Equal((260, 115, 75), (Rows.Value.Count(r => r.Realistic), Rows.Value.Count(r => r.Realistic && r.Same), Rows.Value.Count(r => !r.Realistic && !r.Same)));
    }

    [Fact]
    public void National_ids_are_format_valid()
    {
        var rows = Rows.Value;
        var customerIds = rows.Select(r => r.Subject.Identification).Where(d => d?.Type == "TW_NATIONAL_ID").Select(d => d!.Number).ToList();
        Assert.Equal((240, 240), (customerIds.Count, customerIds.Count(TaiwanIds.IsNationalId)));
        string ListId(Row r) => r.Outcome.Alert!.Profile.Identifications!.Single().Number;
        var others = rows.Where(r => r.Kind is "NUMBER_ONE_OFF" or "NUMBER_TRANSPOSED").ToList();
        Assert.Equal((30, 30), (others.Count(r => TaiwanIds.IsNationalId(ListId(r))), others.Count(r => ListId(r) != r.Subject.Identification!.Number)));
        int Differences(Row row) => ListId(row).Zip(row.Subject.Identification!.Number).Count(pair => pair.First != pair.Second);
        Assert.All(others.Where(r => r.Kind == "NUMBER_ONE_OFF"), row => Assert.InRange(Differences(row), 1, 2));
        Assert.All(others.Where(r => r.Kind == "NUMBER_TRANSPOSED"), row => Assert.Equal(3, Differences(row)));
        Assert.Equal(0, rows.Where(r => r.Kind == "C_NUMBER_TYPO").Count(r => TaiwanIds.IsNationalId(ListId(r))));
    }

    [Fact]
    public void Every_pair_is_read_and_found()
    {
        var o = Rows.Value.Select(r => r.Outcome).ToList();
        Assert.Equal((335, 335), (o.Count(x => x.Alert is not null), o.Count(x => x.FieldErrors.Count == 0)));
        Assert.Equal(335, o.Count(x => x.ConditionRight));
    }

    private const string Consistent = ReasonCodes.ConsistentAtAvailablePrecision,
        None = ReasonCodes.NoNonPrerequisiteSupport, Partial = ReasonCodes.PartialSupportOnly, DocConflict = ReasonCodes.DocumentIdentityConflict,
        Downgraded = ReasonCodes.FullDobConflict + "+" + ReasonCodes.SourceQualityDowngrade;

    private static readonly Dictionary<(string, IdentityDecision, string), int> DecisionsPerKind = new()
    {
        [("SAME_NAME_FULL_DOB", ProbableMatch, Consistent)] = 15,
        [("SAME_NAME_BIRTH_YEAR", ProbableMatch, Consistent)] = 15,
        [("JAN1_LIST_SIDE", ProbableMatch, Consistent)] = 15,
        [("JAN1_BOTH_SIDES", ProbableMatch, Consistent)] = 15,
        [("NUMBER_OTHER_TYPE", Review, None)] = 15,
        [("NUMBER_OTHER_COUNTRY", Review, None)] = 15,
        [("NUMBER_ONE_OFF", Review, DocConflict)] = 15,
        [("NUMBER_TRANSPOSED", NoMatch, ReasonCodes.NationalIdConflict)] = 15,
        [("RECYCLED_WITH_DOB_GENDER", Review, Downgraded)] = 9,
        [("RECYCLED_WITH_DOB_GENDER", Review, ReasonCodes.GenderConflict + "+" + ReasonCodes.SourceQualityDowngrade)] = 1,
        [("RECYCLED_BARE", Match, DirectDocumentMatch.Reason)] = 10,
        [("RECYCLED_SAME_YEAR", Match, DirectDocumentMatch.Reason)] = 10,
        [("RELATIVE_FAR", NoMatch, ReasonCodes.FullDobConflict)] = 10,
        [("RELATIVE_NEAR", Review, Partial)] = 10,
        [("TWIN", Review, Partial)] = 15,
        [("SAME_NAME_DOB_ADDRESS", ProbableMatch, Consistent)] = 15,
        [("SAME_NAME_ADDRESS", Review, None)] = 10,
        [("NUMBER_NO_COUNTRY", Review, None)] = 10,
        [("C_NUMBER_TYPO", ProbableMatch, Consistent)] = 15,
        [("C_NAME_FORM", Match, DirectDocumentMatch.Reason)] = 15,
        [("C_NO_LIST_DOB", Match, DirectDocumentMatch.Reason)] = 15,
        [("C_LIST_DOB_YEAR", Match, DirectDocumentMatch.Reason)] = 15,
        [("C_PASSPORT_RENEWED", Review, DocConflict)] = 15,
        [("C_DOB_WITHIN_TWO", Match, DirectDocumentMatch.Reason)] = 15,
        [("C_DOB_BEYOND_TWO", Review, Downgraded)] = 15,
        [("C_NUMBER_NO_COUNTRY", ProbableMatch, Consistent)] = 10,
    };

    [Fact]
    public void Product_today_per_kind()
    {
        var (p, n) = (ProbableMatch, NoMatch);
        Assert.Equal(DecisionsPerKind, Rows.Value.GroupBy(x => (x.Kind, x.Outcome.Alert!.Identity.Decision, Code(x.Outcome.Alert.Identity))).ToDictionary(g => g.Key, g => g.Count()));

        var alerts = Rows.Value.Select(x => x.Outcome).ToList();
        Assert.Equal((0, 25, 105), (alerts.Count(x => x.Truth.SamePerson && x.Alert!.Identity.Decision == n),
            alerts.Count(x => x.Alert!.PairResult == ScreeningAssessment.NoHit), alerts.Count(x => SyntheticMeasure.IsAutomatic(x.Alert?.PairResult))));
        Assert.Equal((60, 15), (Rows.Value.Count(x => x.Realistic && !x.Same && x.Outcome.Alert!.Identity.Decision == p),
            Rows.Value.Count(x => !x.Realistic && x.Outcome.Alert!.Identity.Decision == p)));
        Assert.Equal(new Dictionary<(string, ComparisonStatus, bool), int>
        {
            [("name:wade-giles-only", ComparisonStatus.Exact, false)] = 5,
            [("name:pinyin-only", ComparisonStatus.Partial, false)] = 5,
            [("name:simplified-only", ComparisonStatus.Exact, true)] = 5,
        }, alerts.Where(x => x.Truth.Tags[0] == "adv:C_NAME_FORM").Select(x => (x.Truth.Tags[1], x.Alert!.Identity.Evidence[EvidenceGroup.Name]))
            .GroupBy(x => (x.Item1, x.Item2.Status, x.Item2.Detail == Findings.VariantCharacters)).ToDictionary(g => g.Key, g => g.Count()));
        Assert.Equal(5, alerts.Count(x => x.Truth.Tags.Contains("name:pinyin-only") && x.Alert!.Identity.Evidence[EvidenceGroup.Name].Detail == Findings.RomanizationVariant));
        Assert.Equal(5, alerts.Count(x => x.Truth.Tags.Contains("name:wade-giles-only") && !x.Case.Subject.Names.Contains(x.Truth.Fields.Names[0], StringComparer.OrdinalIgnoreCase)));
    }

    [Fact]
    public void The_product_decides_133_of_359_end_to_end_pairs_with_seven_correct_matches()
    {
        var (_, outcomes) = SyntheticEndToEndSet.Set.Value;
        var matches = outcomes.Where(o => o.Alert?.Identity.Decision == IdentityDecision.Match).ToList();
        Assert.Equal((359, 7, 0, 133), (outcomes.Count, matches.Count(o => o.Truth.SamePerson), matches.Count(o => !o.Truth.SamePerson),
            outcomes.Count(o => SyntheticMeasure.IsAutomatic(o.Alert?.PairResult))));
        Assert.All(matches, o => Assert.Equal(ScreeningAssessment.Hit, o.Alert!.PairResult));
    }
}
