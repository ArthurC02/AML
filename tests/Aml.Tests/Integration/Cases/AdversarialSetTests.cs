using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.PairEvidence;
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
        public bool Realistic => SyntheticCaseGenerator.AdversarialKinds.FirstOrDefault(k => k.Code == Kind)?.Realistic ?? true;

        public bool Matches(DocumentRule rule) => DocumentMatch.Matches(rule, Subject, Outcome.Alert!);
    }

    private static readonly DocumentRule[] AllRules = Enum.GetValues<DocumentRule>();

    private static readonly Lazy<IReadOnlyList<SyntheticCase>> Cases = new(SyntheticCaseGenerator.Adversarial);

    private static readonly Lazy<List<Row>> Rows = new(() =>
        [.. SyntheticMeasure.Run(Cases.Value, SyntheticAssumptions.Default.AsOf).Select(o => ToRow(o, o.Case.Candidates[0].Tags[0][4..]))]);

    private static Row ToRow(PairOutcome o, string kind) => new(kind, o.Truth.SamePerson, o, TxtCaseReader.ReadFiles(o.Case.Files).Subject);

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
        Assert.Equal("3E9B9F549814FA45", SyntheticCaseGenerator.Digest(cases));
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
    public void Rules_B_B_prime_and_B_double_prime_per_kind()
    {
        Assert.Equal(new Dictionary<string, int[]>
        {
            ["NUMBER_OTHER_TYPE"] = [15, 0, 0, 0, 0],
            ["NUMBER_OTHER_COUNTRY"] = [15, 0, 0, 0, 0],
            ["RECYCLED_BARE"] = [10, 10, 10, 0, 0],
            ["RECYCLED_SAME_YEAR"] = [10, 10, 10, 10, 10],
            ["NUMBER_NO_COUNTRY"] = [10, 0, 10, 0, 0],
            ["C_NAME_FORM"] = [15, 15, 15, 15, 15],
            ["C_NO_LIST_DOB"] = [15, 15, 15, 0, 0],
            ["C_LIST_DOB_YEAR"] = [15, 15, 15, 15, 15],
            ["C_DOB_WITHIN_TWO"] = [15, 15, 15, 0, 15],
            ["C_NUMBER_NO_COUNTRY"] = [10, 0, 10, 0, 0],
        }, Rows.Value.GroupBy(x => x.Kind).Select(g => (g.Key, Counts: AllRules.Select(rule => g.Count(r => r.Matches(rule))).ToArray()))
            .Where(x => x.Counts.Any(n => n > 0)).ToDictionary(x => x.Key, x => x.Counts));
    }

    private static (int Right, int Wrong) Totals(List<Row> rows, DocumentRule rule) => (rows.Count(r => r.Same && r.Matches(rule)), rows.Count(r => !r.Same && r.Matches(rule)));

    [Fact]
    public void Totals_on_both_sets()
    {
        var realistic = Rows.Value.Where(r => r.Realistic).ToList();
        Assert.Equal(new (int, int)[] { (70, 10), (60, 0), (70, 10), (30, 0), (45, 0) }, AllRules.Select(rule => Totals(realistic, rule)));
        var limit = Rows.Value.Where(r => !r.Realistic).ToList();
        Assert.Equal(new (int, int)[] { (0, 50), (0, 20), (0, 20), (0, 10), (0, 10) }, AllRules.Select(rule => Totals(limit, rule)));

        var existing = SyntheticEndToEndSet.Set.Value.Outcomes.Where(o => o.Alert is not null).Select(o => ToRow(o, o.Truth.Kind.ToString())).ToList();
        var own = existing.Where(r => r.Same && r.Outcome.Case.Subject.IdentificationNumber is { } n && r.Outcome.Truth.Fields.IdentificationNumbers.Contains(n)).ToList();
        Assert.Equal(new (int, int)[] { (7, 0), (7, 0), (7, 0), (5, 0), (5, 0) }, AllRules.Select(rule => Totals(existing, rule)));
        Assert.Equal((7, 5, 5), (own.Count, own.Count(r => DocumentMatch.AgreesExactly(r.Outcome.Case.Subject.Dob, r.Outcome.Truth.Fields.Dobs)),
            own.Count(r => r.Outcome.Case.Subject.Dob is { } d && r.Outcome.Truth.Fields.Dobs.Any(x => !d.IsMoreThanYearsApart(x, EvidenceBuilder.DobToleranceYears)))));
    }

    [Fact]
    public void The_product_matches_the_60_realistic_customers_and_the_20_reissued_number_strangers_at_the_known_limit()
    {
        Assert.All(Rows.Value, row => Assert.Equal(row.Matches(DocumentRule.BPrime), row.Outcome.Alert!.Identity.Decision == IdentityDecision.Match));
        var matches = Rows.Value.Where(r => r.Outcome.Alert!.Identity.Decision == IdentityDecision.Match).ToList();
        Assert.Equal((60, 0), (matches.Count(r => r.Realistic && r.Same), matches.Count(r => r.Realistic && !r.Same)));
        Assert.Equal(new Dictionary<string, int> { ["RECYCLED_BARE"] = 10, ["RECYCLED_SAME_YEAR"] = 10 },
            matches.Where(r => !r.Realistic && !r.Same).GroupBy(r => r.Kind).ToDictionary(g => g.Key, g => g.Count()));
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
