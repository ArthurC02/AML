using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.SharedKernel;
using Aml.Infra.PublicTextReading.Ollama;
using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Aml.Tests.Synthetic;
using static Aml.Tests.SyntheticEndToEndSet;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(Core.Cases.CaseAnalyzer))]
public class SyntheticSetTests
{
    [Fact]
    public void The_generator_is_deterministic()
    {
        var (cases, _) = Set.Value;
        var again = SyntheticCaseGenerator.Generate();
        Assert.Equal(SyntheticCaseGenerator.Digest(cases), SyntheticCaseGenerator.Digest(again));
        Assert.Equal("5726E954C02390E3", SyntheticCaseGenerator.Digest(cases));
        var candidates = cases.SelectMany(c => c.Candidates).ToList();
        Assert.Equal((300, 58, 359, 147), (cases.Count, cases.Count(c => c.Html), candidates.Count, candidates.Count(t => t.SamePerson)));
        Assert.Equal(100, SyntheticCaseGenerator.External(cases).Count);
        Assert.NotEqual(SyntheticCaseGenerator.Digest(cases), SyntheticCaseGenerator.Digest(SyntheticCaseGenerator.Generate(SyntheticAssumptions.Default with { Seed = 1 })));
    }

    [Fact]
    public void Headline_figures_as_the_plan_states()
    {
        var (_, o) = Set.Value;
        var alerts = o.Where(x => x.Alert is not null).ToList();
        int Id(IdentityDecision d, bool? same = null) => alerts.Count(x => x.Alert!.Identity.Decision == d && (same is null || x.Truth.SamePerson == same));

        Assert.Equal((359, 359, 359), (alerts.Count, o.Count(x => x.FieldErrors.Count == 0), alerts.Count(x => x.Alert!.CandidateRows == x.Truth.CandidateRows)));
        Assert.Equal((350, 9), (alerts.Count(x => x.ConditionRight), alerts.Count(x => x.Alert!.Conditions.Any(c => c.Type == ListType.Sanction && c.Status == ConditionStatus.Unknown))));
        Assert.Equal((224, 224), (alerts.Count(x => x.StageRight == true), alerts.Count(x => x.StageRight is not null)));

        Assert.Equal((133, 128), (o.Count(x => SyntheticMeasure.IsAutomatic(x.Alert?.PairResult)), o.Count(x => x.Loss.StartsWith("right", StringComparison.Ordinal))));
        AssertHardConflicts(alerts);
        Assert.Equal(226, o.Count(x => x.Alert?.PairResult == ScreeningAssessment.Review));
        Assert.Equal((20, 8, 3), (alerts.Count(x => x.Truth.Kind == RecordKind.CourtRuling && !x.Truth.SamePerson && x.Alert!.PairResult == ScreeningAssessment.NoHit),
            alerts.Count(x => x.Truth.Kind == RecordKind.CourtRuling && !x.Truth.SamePerson && x.Alert!.ReviewPriority == ReviewPriority.Low),
            alerts.Count(x => x.Truth.Kind == RecordKind.CourtRuling && !x.Truth.SamePerson && x.Alert!.ReviewPriority == ReviewPriority.Normal)));
        int NoHit(RecordKind k) => o.Count(x => x.Truth.Kind == k && x.Alert?.PairResult == ScreeningAssessment.NoHit && !x.Truth.SamePerson);
        Assert.Equal((23, 15, 12, 0), (NoHit(RecordKind.Sanction), NoHit(RecordKind.Pep), NoHit(RecordKind.Rca), o.Count(x => x.Alert?.PairResult == ScreeningAssessment.NoHit && x.Truth.SamePerson)));
        Assert.Equal((126, 126, 50, 44), (Id(IdentityDecision.NoMatch), Id(IdentityDecision.NoMatch, false), Id(IdentityDecision.ProbableMatch), Id(IdentityDecision.ProbableMatch, true)));

        var ageAfterGender = alerts.Where(x => x.Truth.Tags.Contains("text:age") && x.Truth.Tags.Contains("text:gender") && !x.Truth.Tags.Contains("text:masked-name")).ToList();
        Assert.Equal((50, 50), (ageAfterGender.Count(x => x.Alert!.Identity.Evidence.ContainsKey(EvidenceGroup.StatedAge)), ageAfterGender.Count));
        Assert.Equal((38, 0), (alerts.Count(x => x.Alert!.Identity.Evidence.GetValueOrDefault(EvidenceGroup.StatedAge)?.Status == ComparisonStatus.Conflict),
            alerts.Count(x => x.Truth.SamePerson && x.Alert!.Identity.Evidence.GetValueOrDefault(EvidenceGroup.StatedAge)?.Status == ComparisonStatus.Conflict)));
    }

    private static void AssertHardConflicts(List<PairOutcome> alerts)
    {
        var differentIds = Assert.Single(alerts, x => x.Alert!.Identity.HardConflict == ReasonCodes.NationalIdConflict);
        Assert.Equal((RecordKind.WantedList, false, ScreeningAssessment.Review, "2+"),
            (differentIds.Truth.Kind, differentIds.Truth.SamePerson, differentIds.Alert!.PairResult, differentIds.DataCarried));
        Assert.Equal([ReasonCodes.NationalIdConflict, ReasonCodes.SourceQualityDowngrade], differentIds.Alert.Identity.ReasonCodes);
        Assert.Equal((34, 0), (alerts.Count(x => x.Alert!.Identity.HardConflict == ReasonCodes.StatedDobConflict),
            alerts.Count(x => x.Alert!.Identity.HardConflict == ReasonCodes.StatedDobConflict && x.Truth.SamePerson)));
        Assert.Equal((8, 8, 0), (alerts.Count(x => x.Alert!.Identity.HardConflict == ReasonCodes.GenderConflict),
            alerts.Count(x => x.Alert!.Identity.HardConflict == ReasonCodes.GenderConflict && x.Alert.Identity.Decision == IdentityDecision.NoMatch),
            alerts.Count(x => x.Alert!.Identity.HardConflict == ReasonCodes.GenderConflict && x.Truth.SamePerson)));
        Assert.Equal(new Dictionary<RecordKind, int> { [RecordKind.News] = 13, [RecordKind.PressRelease] = 13, [RecordKind.CourtRuling] = 8 },
            alerts.Where(x => x.Alert!.Identity.HardConflict == ReasonCodes.StatedDobConflict).GroupBy(x => x.Truth.Kind).ToDictionary(g => g.Key, g => g.Count()));
    }

    [Fact]
    public void Legal_stage_split_as_the_plan_states()
    {
        var staged = Set.Value.Outcomes.Where(x => x.StageRight is not null).ToList();
        string Kind(PairOutcome x) => x.Truth.Kind switch
        {
            RecordKind.WantedList => "wanted list",
            RecordKind.CourtRuling => x.Truth.Tags.Contains("text:judgment") ? "judgment" : "court release",
            RecordKind.News => "news",
            _ => "press release",
        };
        Assert.Equal(new Dictionary<string, (int, int)>
        {
            ["wanted list"] = (36, 36),
            ["judgment"] = (26, 26),
            ["news"] = (73, 73),
            ["press release"] = (60, 60),
            ["court release"] = (29, 29),
        }, staged.GroupBy(Kind).ToDictionary(g => g.Key, g => (g.Count(x => x.StageRight == true), g.Count())));
    }

    [Fact]
    public void Losses_as_the_plan_states()
    {
        var o = Set.Value.Outcomes;
        Assert.Equal(new Dictionary<string, int>
        {
            ["identity: REVIEW, row 6 no support beyond the prerequisites"] = 148,
            ["identity: REVIEW, source quality downgrade"] = 1,
            ["right: NoHit"] = 121,
            ["identity: REVIEW, hard conflict NATIONAL_ID_CONFLICT downgraded (source quality)"] = 1,
            ["right: Hit"] = 7,
            ["identity: PROBABLE_MATCH, direct document match not established"] = 42,
            ["identity: REVIEW, row 5 partial support"] = 25,
            ["WRONG condition: Sanction Unknown, truth does not hold"] = 5,
            ["identity: PROBABLE_MATCH for another person"] = 5,
            ["condition: Sanction Unknown, truth does not hold"] = 4,
        }, o.GroupBy(x => x.Loss).ToDictionary(g => g.Key, g => g.Count()));
    }

    private static (int, int, int, int, int) Row(IEnumerable<PairOutcome> rows)
    {
        var x = rows.ToList();
        int S3(IdentityDecision d, bool? same) => x.Count(p => (p.Alert!.Identity.Decision == d
            || d == IdentityDecision.ProbableMatch && p.Alert.Identity.Decision == IdentityDecision.Match) && (same is null || p.Truth.SamePerson == same));
        return (x.Count, S3(IdentityDecision.NoMatch, null), S3(IdentityDecision.NoMatch, false), S3(IdentityDecision.ProbableMatch, null), S3(IdentityDecision.ProbableMatch, true));
    }

    [Fact]
    public void Identity_per_kind_as_the_plan_states()
    {
        var alerts = Set.Value.Outcomes.Where(x => x.Alert is not null).ToList();
        Assert.Equal((359, 126, 126, 57, 51), Row(alerts));
        Assert.Equal(new Dictionary<string, (int, int, int, int, int)>
        {
            ["Sanction"] = (45, 23, 23, 12, 10),
            ["Pep"] = (52, 15, 15, 9, 8),
            ["Rca"] = (38, 12, 12, 2, 2),
            ["WantedList"] = (36, 7, 7, 15, 13),
            ["News"] = (73, 28, 28, 7, 6),
            ["PressRelease"] = (60, 21, 21, 4, 4),
            ["CourtRuling"] = (55, 20, 20, 8, 8),
            ["carries 0"] = (100, 5, 5, 0, 0),
            ["carries 1"] = (155, 70, 70, 24, 19),
            ["carries 2+"] = (104, 51, 51, 33, 32),
        }, alerts.GroupBy(x => x.Truth.Kind.ToString()).Concat(alerts.GroupBy(x => "carries " + x.DataCarried)).ToDictionary(g => g.Key, Row));
    }

    [Fact]
    public void Birth_date_tolerance_as_the_plan_states()
    {
        var alerts = Set.Value.Outcomes.Where(x => x.Alert is not null).ToList();
        bool Tolerant(PairOutcome x) => x.Alert!.Identity.Evidence[EvidenceGroup.DateOfBirth].Detail == ReasonCodes.DobAgreesWithinTolerance;

        var strangers = alerts.Where(x => !x.Truth.SamePerson && x.Case.Subject.Dob is not null && x.Truth.Fields.Dobs.Count > 0).ToList();
        Assert.Equal((95, 14), (strangers.Count, strangers.Count(x => x.Truth.Fields.Dobs.Any(d => !x.Case.Subject.Dob!.Value.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears)))));

        foreach (var same in new[] { false, true })
        {
            var t = alerts.Where(x => Tolerant(x) && x.Truth.SamePerson == same).ToList();
            Assert.Equal(same ? (1, 0, 0) : (10, 4, 0),
                (t.Count, t.Count(x => x.Alert!.Identity.Decision == IdentityDecision.ProbableMatch), t.Count(x => x.Alert!.Identity.Decision == IdentityDecision.Match)));
        }

        var typos = alerts.Where(x => x.Truth.Tags.Contains("dob:typo")).ToList();
        Assert.Equal((2, 0), (typos.Count, typos.Count(x => x.Alert!.Identity.Decision == IdentityDecision.NoMatch)));

        Assert.Equal(0, alerts.Count(x => x.Alert!.Identity.Decision == IdentityDecision.NoMatch && x.Truth.SamePerson || x.Alert!.Identity.Decision == IdentityDecision.Match && !x.Truth.SamePerson));
    }

    [Fact]
    public void Report()
    {
        var (cases, outcomes) = Set.Value;
        Write(SyntheticReport.Write(cases, outcomes, SyntheticCaseGenerator.External(cases)));
    }

    [Fact]
    public void Report_with_the_stage_models()
    {
        var (model, url, llm) = (Environment.GetEnvironmentVariable("AML_STAGE_MODEL"), Environment.GetEnvironmentVariable("AML_STAGE_LLM_URL"), Environment.GetEnvironmentVariable("AML_STAGE_LLM_MODEL"));
        Assert.SkipWhen(string.IsNullOrEmpty(model) || string.IsNullOrEmpty(url) || string.IsNullOrEmpty(llm),
            "AML_STAGE_MODEL, AML_STAGE_LLM_URL or AML_STAGE_LLM_MODEL is not set: the models are outside the repository");
        using var classifier = new OnnxStageClassifier(model!);
        using var http = new HttpClient { BaseAddress = new Uri(url!), Timeout = TimeSpan.FromMinutes(2) };
        var cases = Set.Value.Cases;
        var outcomes = SyntheticMeasure.Run(cases, SyntheticAssumptions.Default.AsOf, [classifier, new OllamaStageReader(http, llm!)]);
        Write(SyntheticReport.Write(cases, outcomes, []));
    }

    private static void Write(string report)
    {
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        if (Environment.GetEnvironmentVariable("AML_SYNTHETIC_REPORT") is { Length: > 0 } path) File.WriteAllText(path, report);
    }
}
