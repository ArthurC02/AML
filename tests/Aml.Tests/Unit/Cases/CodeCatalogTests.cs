using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Cases;

/// <summary>Every code the Golden Cases emit is in the catalog with a name and a description; augmented cases check theirs in Augment.</summary>
public class CodeCatalogTests
{
    [Fact]
    public void Every_job_error_code_is_in_the_catalog()
    {
        string[] codes = [CaseAnalysisJob.InvalidInput, BatchService.InvalidPayload, BatchService.Timeout, BatchService.LeaseExpired,
            BatchService.ReleaseLimit, BatchService.JobNotOnThisHost, StageAnswerMissingException.Code,
            CasePageReanalysis.InputSuperseded, SearchService.PagesPending, CasePagesService.PagesPending, Core.Search.WebSearchCodes.ProviderFault,
            BatchService.ExceptionCode(new InvalidOperationException())];
        Assert.All(codes, c => Assert.Equal("JOB_ERROR", CodeCatalog.Find(c)?.Kind));
    }

    // pipeline-api-and-batch.md#errors: the bank host titles a problem from the catalog; every code its endpoints, problem
    // handlers and the shared responses name (their upper-case constants), and the code of every status, has an entry.
    [Fact]
    public void Every_problem_code_of_the_bank_host_has_a_catalog_text()
    {
        var codes = ProblemCodeConstants.Of(typeof(Program).Assembly, typeof(Aml.Hosting.Host.ProblemResponses).Assembly)
            .Concat(Enumerable.Range(400, 200).Select(Aml.Hosting.Host.ProblemResponses.CodeOf)).Distinct().ToList();
        Assert.Contains("PAGE_UNUSABLE", codes);
        Assert.All(codes, c => Assert.True(CodeCatalog.All.ContainsKey(c), c));
    }

    // pipeline-api-and-batch.md#result-labels: every result code resolves, named by its label; HIT shares its entry with the condition status.
    [Fact]
    public void Every_result_code_is_in_the_catalog_named_by_its_label()
    {
        foreach (var r in Enum.GetValues<Core.Cases.Assessment.ScreeningAssessment>())
        {
            var entry = CodeCatalog.Find(Core.SharedKernel.EnumCodes.Code(r));
            Assert.NotNull(entry);
            Assert.Equal(r == Core.Cases.Assessment.ScreeningAssessment.Hit ? ("CONDITION_STATUS", $"條件成立／{Core.Cases.Assessment.ResultLabels.Of(r)}") : ("SCREENING_RESULT", Core.Cases.Assessment.ResultLabels.Of(r)),
                (entry.Kind, entry.Name));
        }
    }

    [Fact]
    public void Every_source_condition_value_is_in_the_catalog()
    {
        Enum[] values = [.. Enum.GetValues<ListType>().Cast<Enum>(), .. Enum.GetValues<ConditionStatus>().Cast<Enum>(),
            .. Enum.GetValues<ConditionBasis>().Cast<Enum>(), .. Enum.GetValues<LegalStage>().Cast<Enum>(),
            .. Enum.GetValues<Aml.Core.PublicTextReading.NewsEventType>().Cast<Enum>(), .. Enum.GetValues<Aml.Core.PublicTextReading.NewsCertainty>().Cast<Enum>(),
            .. Enum.GetValues<Aml.Core.PublicTextReading.NewsMatch>().Cast<Enum>(), .. Enum.GetValues<Aml.Core.PublicTextReading.NewsSource>().Cast<Enum>(),
            .. Enum.GetValues<Aml.Core.PublicTextReading.NewsParty>().Cast<Enum>(), .. Enum.GetValues<Aml.Core.PublicTextReading.Pages.PersonReadBy>().Cast<Enum>()];
        Assert.All(values, v => Assert.NotNull(CodeCatalog.Find(System.Text.Json.JsonSerializer.Serialize(v, v.GetType(), CaseJson.Options).Trim('"'))));
    }

    // The page judgment's values (external-sources.md#page-judgment): each its own entry of its own kind, all of them and no other.
    [Theory]
    [InlineData(typeof(Aml.Core.PublicTextReading.Pages.PageJudgmentStatus), "PAGE_JUDGMENT_STATUS")]
    [InlineData(typeof(Aml.Core.PublicTextReading.Pages.PageCategory), "PAGE_CATEGORY")]
    [InlineData(typeof(Aml.Core.PublicTextReading.Pages.PageTier), "PAGE_TIER")]
    [InlineData(typeof(Aml.Core.PublicTextReading.Pages.PagePartyKind), "PAGE_PARTY_KIND")]
    [InlineData(typeof(Aml.Core.SharedKernel.OrganisationNameLevel), "PAGE_FIRM_NAME_STATUS")]
    [InlineData(typeof(Aml.Core.Search.SearchQueryOutcome), "SEARCH_QUERY_OUTCOME")]
    [InlineData(typeof(Aml.Core.Search.SearchResultOutcome), "SEARCH_RESULT_OUTCOME")]
    [InlineData(typeof(Aml.Core.Search.PageOutcome), "PAGE_OUTCOME")]
    public void Every_page_judgment_value_is_in_the_catalog_as_its_own_kind(Type type, string kind)
    {
        var codes = Enum.GetValues(type).Cast<Enum>().Select(v => System.Text.Json.JsonSerializer.Serialize(v, type, CaseJson.Options).Trim('"')).Order().ToList();
        Assert.Equal(codes, CodeCatalog.All.Values.Where(e => e.Kind == kind).Select(e => e.Code).Order());
    }

    // The evidence score writes each row's source kind, and the workbook's 證據分數 sheet marks identity rows IDENTITY: each is
    // its own entry, never another kind's code of the same spelling.
    [Fact]
    public void Every_score_source_kind_and_the_identity_marker_is_in_the_catalog_as_its_own_kind()
    {
        Assert.All(Enum.GetValues<Aml.Core.Cases.Scoring.SourceKind>(), v => Assert.Equal("SCORE_SOURCE", CodeCatalog.Find(Aml.Core.SharedKernel.EnumCodes.Code(v))?.Kind));
        Assert.Equal(4, CodeCatalog.All.Values.Count(e => e.Kind == "SCORE_SOURCE"));
        Assert.Equal("SCORE_SUBJECT", CodeCatalog.Find(Aml.Infra.Cases.Excel.CaseWorkbook.IdentityRows)?.Kind);
    }

    [Fact]
    public void Every_legal_stage_rule_is_in_the_catalog_and_nothing_else_is_of_its_kind()
    {
        var rules = typeof(StageBasis).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).Order().ToList();
        Assert.Equal(11, rules.Count);
        Assert.Equal(rules, CodeCatalog.All.Values.Where(e => e.Kind == "LEGAL_STAGE_BASIS").Select(e => e.Code).Order());
    }

    [Theory]
    [InlineData("CLASSIFIER_LLM", "STAGE_SECOND_LOOK_PATTERN")]
    [InlineData("CONFIRMED", "STAGE_SECOND_LOOK_OUTCOME")]
    [InlineData("NOT_CONFIRMED", "STAGE_SECOND_LOOK_OUTCOME")]
    [InlineData("NO_ANSWER", "STAGE_SECOND_LOOK_OUTCOME")]
    public void The_second_look_records_catalogued_patterns_and_outcomes(string code, string kind) =>
        Assert.Equal(kind, CodeCatalog.Find(code)?.Kind);

    internal static void AssertKnown(CaseInput input, CaseAnalysis a)
    {
        var missing = EmittedCodes.Of(input, a).Where(c => !CodeCatalog.All.ContainsKey(c)).ToList();
        Assert.True(missing.Count == 0, "Not in CodeCatalog: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("GC-01")]
    [InlineData("GC-02")]
    [InlineData("GC-03")]
    [InlineData("GC-11")]
    [InlineData("GC-12")]
    public void Golden_case_codes_are_in_the_catalog(string gc)
    {
        var input = TxtCaseReader.Read(GoldenCaseTests.Folder(gc));
        AssertKnown(input, CaseAnalyzer.Analyze(input, TestDates.AsOf));
    }

    [Fact]
    public void Every_entry_has_a_name_a_description_and_its_own_key() =>
        Assert.All(CodeCatalog.All, kv =>
        {
            Assert.Equal(kv.Key, kv.Value.Code);
            Assert.False(string.IsNullOrWhiteSpace(kv.Value.Name) || string.IsNullOrWhiteSpace(kv.Value.Description), kv.Key);
        });

    [Fact]
    public void Every_entry_points_at_an_existing_doc_section()
    {
        var root = Path.GetFullPath(Path.Combine(GoldenCaseTests.Folder("GC-01"), "..", "..", ".."));
        // GitHub heading anchors: lower case, punctuation dropped, spaces to hyphens.
        static string Slug(string heading) => string.Concat(heading.Trim().ToLowerInvariant()
            .Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Replace(' ', '-');
        Assert.All(CodeCatalog.All.Values.Select(e => e.Doc).Distinct(), doc =>
        {
            var (file, anchor) = (doc.Split('#')[0], doc.Split('#')[1]);
            var headings = File.ReadLines(Path.Combine(root, file)).Where(l => l.StartsWith('#')).Select(l => Slug(l.TrimStart('#')));
            Assert.Contains(anchor, headings);
        });
    }
}
